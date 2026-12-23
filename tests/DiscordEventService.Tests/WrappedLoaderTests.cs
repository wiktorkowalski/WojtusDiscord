using System.Reflection;
using DiscordEventService.Configuration;
using DiscordEventService.Controllers;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Dtos;
using DiscordEventService.Infrastructure.Auth;
using DiscordEventService.Services.Wrapped;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DiscordEventService.Tests;

// The Wrapped dataset against a real Postgres: the rules the loader applies for every calculator
// (bots out, hidden channels out, threads rolled up, messages to a bot marked, reactions folded),
// and the service on top of it, as the controller calls it.
public sealed class WrappedLoaderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const ulong GuildId = 9001;
    private const ulong Ala = 11;
    private const ulong Bob = 12;
    private const ulong Bot = 13;
    private const ulong General = 1;
    private const ulong Thread = 2;
    private const ulong Secret = 3;
    private const ulong PrivateThread = 4;

    // A few days back, so that every message is in the past whenever the test runs.
    private static readonly DateTime Start = DateTime.UtcNow.Date.AddDays(-3).AddHours(12);

    // What the controller hands to the index: here an admin with the preview on.
    private static readonly WrappedAccessDto AdminAccess = new(OpenToMembers: false, SeesEveryone: true, OwnerOnly: false);

    private DiscordDbContext _db = null!;
    private Guid _guild;
    private readonly Dictionary<ulong, Guid> _users = [];
    private readonly Dictionary<ulong, Guid> _channels = [];

    public async Task InitializeAsync()
    {
        _db = NewContext();
        await _db.Database.MigrateAsync();

        // One database for the class, a fresh seed for every test.
        await _db.ReactionEvents.ExecuteDeleteAsync();
        await _db.Messages.ExecuteDeleteAsync();
        await _db.Members.ExecuteDeleteAsync();
        await _db.Channels.ExecuteDeleteAsync();
        await _db.Users.ExecuteDeleteAsync();
        await _db.Guilds.ExecuteDeleteAsync();

        var guild = new GuildEntity { DiscordId = GuildId, Name = "Testowo" };
        _db.Guilds.Add(guild);
        await _db.SaveChangesAsync();
        _guild = guild.Id;

        await AddUserAsync(Ala, "ala", nickname: "Ala z bloku");
        await AddUserAsync(Bob, "bob");
        await AddUserAsync(Bot, "rythm", isBot: true);
        await AddChannelAsync(General, "general", ChannelType.Text);
        await AddChannelAsync(Thread, "watek", ChannelType.PublicThread, parent: General);
        await AddChannelAsync(Secret, "tajne", ChannelType.Text);
        await AddChannelAsync(PrivateThread, "prywatny", ChannelType.PrivateThread, parent: General);

        AddMessage(1001, Ala, General, 0, "siema ziomki, co tam słychać");
        AddMessage(1002, Bob, Thread, 1, "odpowiedź w wątku", replyTo: 1001);
        AddMessage(1003, Bot, General, 2, "Now playing: despacito");
        AddMessage(1004, Ala, General, 3, "dzięki bocie", replyTo: 1003);
        AddMessage(1005, Bob, General, 4, "!!!play despacito");
        AddMessage(1006, Ala, Secret, 5, "tajne przez poufne");
        AddMessage(1007, Bob, PrivateThread, 6, "tylko dla wybranych");
        AddMessage(1008, Ala, General, 7, "tego już nie ma", deleted: true);

        AddReaction(1001, Bob, "👍", 0, ReactionEventType.Added, 10);
        AddReaction(1001, Bot, "👍", 0, ReactionEventType.Added, 11);
        AddReaction(1002, Ala, "kekw", 777, ReactionEventType.Added, 12);
        AddReaction(1002, Ala, "kekw", 777, ReactionEventType.Removed, 13);
        AddReaction(1006, Bob, "👀", 0, ReactionEventType.Added, 14);
        await _db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _db.DisposeAsync().AsTask();

    [Fact]
    public async Task Load_AppliesTheRulesEveryCalculatorReliesOn()
    {
        var data = await NewLoader(NewContext()).LoadAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.NotNull(data);
        Assert.Equal(GuildId, data.GuildId);
        Assert.Equal("Testowo", data.GuildName);

        // Humans only, hidden places not at all, in time order.
        Assert.Equal([1001UL, 1002UL, 1004UL, 1005UL, 1008UL], data.Messages.Select(m => m.Id));
        Assert.True(data.Users[Bot].IsBot);
        Assert.Equal("Ala z bloku", data.Users[Ala].DisplayName);
        Assert.Equal(Bot, data.MessageAuthors[1003]);

        // A thread counts for its parent, and still knows where it really is.
        var threaded = data.Messages.Single(m => m.Id == 1002);
        Assert.Equal(General, threaded.ChannelId);
        Assert.Equal(Thread, threaded.SourceChannelId);
        Assert.Equal(General, data.Channels[Thread].HomeId);

        // A reply to a bot and a command are said to a machine; a deleted message has no words.
        Assert.False(data.Messages.Single(m => m.Id == 1001).ToBot);
        Assert.True(data.Messages.Single(m => m.Id == 1004).ToBot);
        Assert.True(data.Messages.Single(m => m.Id == 1005).ToBot);
        var deleted = data.Messages.Single(m => m.Id == 1008);
        Assert.True(deleted.IsDeleted);
        Assert.Empty(deleted.Text.Folded);

        // One reaction is still on a message: by a human, on a message that counts.
        var reaction = Assert.Single(data.Reactions);
        Assert.Equal((1001UL, Bob, "👍"), (reaction.Message.Id, reaction.ReactorId, reaction.Emote.Name));
        Assert.Null(reaction.Emote.Id);
    }

    // A webhook posts for a machine, and Discord does not always flag its author as a bot: the
    // four zeros of its discriminator give it away. A deleted account has them too and stays a person.
    [Fact]
    public async Task Load_AWebhookAuthorAndASystemUser_AreBots_AndADeletedAccountIsNot()
    {
        const ulong Hook = 21;
        const ulong Gone = 22;
        const ulong Official = 23;
        const ulong Legacy = 24;
        await AddUserAsync(Hook, "Bot w budowie", discriminator: "0000");
        await AddUserAsync(Gone, "Deleted User 0f0dc4c2", discriminator: "0000");
        await AddUserAsync(Official, "Discord", discriminator: "0", isSystem: true);
        await AddUserAsync(Legacy, "cyd", discriminator: "0042");
        AddMessage(2001, Hook, General, 20, "**Pong!** 42 ms");
        AddMessage(2002, Bob, General, 21, "działa, dzięki", replyTo: 2001);
        AddMessage(2003, Gone, General, 22, "byłem tu kiedyś");
        AddMessage(2004, Official, General, 23, "Wiadomość systemowa");
        AddMessage(2005, Legacy, General, 24, "stare konto, zwykły człowiek");
        await _db.SaveChangesAsync();

        var data = await NewLoader(NewContext()).LoadAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.NotNull(data);
        Assert.True(data.Users[Hook].IsBot);
        Assert.True(data.Users[Official].IsBot);
        Assert.False(data.Users[Legacy].IsBot);
        Assert.False(data.Users[Gone].IsBot);
        Assert.True(data.Users[Gone].IsDeleted);

        Assert.DoesNotContain(data.Messages, m => m.Id is 2001 or 2004);
        Assert.True(data.Messages.Single(m => m.Id == 2002).ToBot);
        Assert.False(data.Messages.Single(m => m.Id == 2003).ToBot);
        Assert.False(data.Messages.Single(m => m.Id == 2005).ToBot);
    }

    // Typing is matched to the channel a message was sent in, so in a thread both must say the thread.
    [Fact]
    public async Task Load_TypingInAThread_KeepsTheChannelTheMessageHas()
    {
        const ulong Thread = 77;
        await AddChannelAsync(Thread, "wątek", ChannelType.PublicThread, parent: General);
        AddMessage(3001, Ala, Thread, 30, "piszę w wątku");
        _db.TypingEvents.Add(new TypingEventEntity
        {
            UserDiscordId = Ala,
            ChannelDiscordId = Thread,
            GuildDiscordId = GuildId,
            StartedAtUtc = Start.AddMinutes(30),
        });
        await _db.SaveChangesAsync();

        var data = await NewLoader(NewContext()).LoadAsync(DateTime.UtcNow, CancellationToken.None);

        var message = data!.Messages.Single(m => m.Id == 3001);
        Assert.Equal(General, message.ChannelId);
        Assert.Equal(message.SourceChannelId, Assert.Single(data.Typing, t => t.ChannelId == Thread).ChannelId);
    }

    // A bot whose account is gone looks like anybody who left. It gives itself away by answering
    // commands within seconds, time after time; somebody who left and once wrote right after a
    // command stays a person, and so does the bot's twin that answered too rarely or too late.
    [Theory]
    [InlineData(10, 2, true)]
    [InlineData(9, 2, false)]
    [InlineData(10, 6, false)]
    public async Task Load_ADeletedAccountThatKeptAnsweringCommands_IsABot(int answers, int secondsLater, bool expectBot)
    {
        const ulong GoneBot = 31;
        const ulong GonePerson = 32;
        await AddUserAsync(GoneBot, "Deleted User 1a2b3c4d", discriminator: "0000");
        await AddUserAsync(GonePerson, "deleted_user_5e6f7a8b9c0d");
        for (var i = 0; i < answers; i++)
        {
            AddMessage(3000 + (2 * (ulong)i), Bob, General, 30 + i, "gd:stats");
            AddMessage(3001 + (2 * (ulong)i), GoneBot, General, 30 + i, "Statystyki serwera: webhook, kanały, role", second: secondsLater);
        }

        AddMessage(3100, Bob, General, 50, "!!!play cos");
        AddMessage(3101, GonePerson, General, 50, "o, znowu muzyka", second: 2);
        AddMessage(3102, GonePerson, General, 52, "byłem tu kiedyś");
        await _db.SaveChangesAsync();

        var data = await NewLoader(NewContext()).LoadAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.NotNull(data);
        Assert.Equal(expectBot, data.Users[GoneBot].IsBot);
        Assert.Equal(expectBot, !data.Messages.Any(m => m.AuthorId == GoneBot));
        Assert.False(data.Users[GonePerson].IsBot);
        Assert.Equal(2, data.Messages.Count(m => m.AuthorId == GonePerson));
    }

    [Fact]
    public async Task Load_WithoutAGuild_IsNull()
    {
        await using var empty = NewContext();
        await empty.ReactionEvents.ExecuteDeleteAsync();
        await empty.Messages.ExecuteDeleteAsync();
        await empty.Members.ExecuteDeleteAsync();
        await empty.Channels.ExecuteDeleteAsync();
        await empty.Guilds.ExecuteDeleteAsync();

        Assert.Null(await NewLoader(empty).LoadAsync(DateTime.UtcNow, CancellationToken.None));

        using var provider = Services();
        using var service = new WrappedService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<WrappedService>.Instance);
        Assert.Null(await service.GetIndexAsync(AdminAccess, CancellationToken.None));
        Assert.Null(await service.GetServerAsync("all", CancellationToken.None));
    }

    [Fact]
    public async Task Service_ServesTheIndexTheServerStoryAndAPersonalOne_AndNothingForABotOrABadPeriod()
    {
        using var provider = Services();
        using var service = new WrappedService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<WrappedService>.Instance);

        var index = await service.GetIndexAsync(AdminAccess, CancellationToken.None);
        Assert.NotNull(index);
        Assert.Equal("Testowo", index.Guild.Name);
        Assert.Same(AdminAccess, index.Access);
        Assert.Equal(5, index.Years.Sum(y => y.Messages));
        Assert.Contains(index.Years, y => y.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) == index.DefaultPeriod);

        var server = await service.GetServerAsync("all", CancellationToken.None);
        Assert.NotNull(server);
        Assert.Equal(5, server.Volume.Messages);
        Assert.Equal([Ala, Bob], server.Members.Select(m => m.Member.Id).Order());

        Assert.NotNull(await service.GetPersonalAsync("all", Ala, CancellationToken.None));
        Assert.Null(await service.GetPersonalAsync("all", Bot, CancellationToken.None));
        Assert.Null(await service.GetPersonalAsync("all", 424242, CancellationToken.None));
        Assert.Null(await service.GetServerAsync("1999", CancellationToken.None));
        Assert.Null(await service.GetServerAsync("drop table", CancellationToken.None));
    }

    // Every action sits behind the Wrapped policy and none loosens it: a personal story holds one
    // member's habits and quotes. Who the policy lets in is tested in WrappedAccessTests.
    [Fact]
    public void Controller_IsBehindTheWrappedPolicy_AndNoActionLoosensIt()
    {
        var authorize = typeof(WrappedController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.Equal(DashboardAuth.WrappedPolicy, authorize?.Policy);
        Assert.DoesNotContain(
            typeof(WrappedController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null || m.GetCustomAttribute<AuthorizeAttribute>() is not null);
    }

    private ServiceProvider Services() => new ServiceCollection()
        .AddDbContext<DiscordDbContext>(o => o.UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention())
        .AddSingleton(Hidden())
        .AddScoped<WrappedDatasetLoader>()
        .BuildServiceProvider();

    private static WrappedDatasetLoader NewLoader(DiscordDbContext db) => new(db, Hidden());

    private static IOptions<ConversationOptions> Hidden()
    {
        var options = new ConversationOptions();
        options.QueryDatabase.HiddenChannelIds = [Secret];
        return Options.Create(options);
    }

    private async Task AddUserAsync(
        ulong discordId, string username, bool isBot = false, string? nickname = null, string? discriminator = "0", bool isSystem = false)
    {
        var user = new UserEntity { DiscordId = discordId, Username = username, IsBot = isBot, Discriminator = discriminator, IsSystem = isSystem };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _users[discordId] = user.Id;
        _db.Members.Add(new MemberEntity { UserId = user.Id, GuildId = _guild, Nickname = nickname, JoinedAtUtc = Start.AddYears(-1) });
        await _db.SaveChangesAsync();
    }

    private async Task AddChannelAsync(ulong discordId, string name, ChannelType type, ulong? parent = null)
    {
        var channel = new ChannelEntity { DiscordId = discordId, GuildId = _guild, Name = name, Type = type, ParentDiscordId = parent };
        _db.Channels.Add(channel);
        await _db.SaveChangesAsync();
        _channels[discordId] = channel.Id;
    }

    private void AddMessage(
        ulong discordId, ulong author, ulong channel, int minute, string content, ulong? replyTo = null, bool deleted = false, int second = 0) =>
        _db.Messages.Add(new MessageEntity
        {
            DiscordId = discordId,
            ChannelId = _channels[channel],
            GuildId = _guild,
            AuthorId = _users[author],
            Content = content,
            ReplyToDiscordId = replyTo,
            CreatedAtUtc = Start.AddMinutes(minute).AddSeconds(second),
            IsDeleted = deleted,
            DeletedAtUtc = deleted ? Start.AddMinutes(minute + 1) : null,
        });

    private void AddReaction(ulong message, ulong user, string emote, ulong emoteId, ReactionEventType type, int minute) =>
        _db.ReactionEvents.Add(new ReactionEventEntity
        {
            MessageDiscordId = message,
            ChannelDiscordId = General,
            UserDiscordId = user,
            GuildDiscordId = GuildId,
            EmoteDiscordId = emoteId,
            EmoteName = emote,
            EventType = type,
            EventTimestampUtc = Start.AddMinutes(minute),
            ReceivedAtUtc = Start.AddMinutes(minute),
        });

    private DiscordDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        return new DiscordDbContext(options);
    }
}
