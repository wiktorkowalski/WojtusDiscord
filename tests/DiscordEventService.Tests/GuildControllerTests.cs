using DiscordEventService.Controllers;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class GuildControllerTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    // Device statuses are DSharpPlus DiscordUserStatus ints: Offline=0, Online=1, Idle=2,
    // DoNotDisturb=4 (NOT ordered by online-ness — that's what the derivation must handle).
    private const ulong GuildSf = 742554855180206203UL;
    private const ulong Alice = 100UL;   // latest desktop=Online -> "online"
    private const ulong Bob = 200UL;     // mobile=Idle -> "idle"
    private const ulong Carol = 300UL;   // offline -> excluded
    private const ulong BotUser = 400UL; // online but bot -> excluded
    private const ulong Dave = 500UL;    // desktop=DnD + mobile=Online -> "online" (priority, not numeric max)

    private DiscordDbContext _db = null!;

    public async Task InitializeAsync()
    {
        _db = NewContext();
        await _db.Database.MigrateAsync();
        await _db.PresenceEvents.ExecuteDeleteAsync();
        await _db.RawEventLogs.ExecuteDeleteAsync();
        await _db.Members.ExecuteDeleteAsync();
        await _db.Channels.ExecuteDeleteAsync();
        await _db.Users.ExecuteDeleteAsync();
        await _db.Guilds.ExecuteDeleteAsync();
        await SeedAsync();
    }

    public Task DisposeAsync() => _db.DisposeAsync().AsTask();

    [Fact]
    public async Task Get_ReturnsCountsAndOnlineDerivation()
    {
        var controller = new GuildController(_db);

        var result = (await controller.Get(default)).Value!;

        Assert.Equal(GuildSf, result.DiscordId);
        Assert.Equal(1, result.MemberCount);   // only Alice has a member row
        Assert.Equal(1, result.ChannelCount);  // one non-deleted channel
        Assert.Equal(5, result.UserCount);
        Assert.NotNull(result.EventSpanStartUtc);

        // Carol (offline) and the bot are excluded; Alice, Bob, Dave remain.
        Assert.Equal(3, result.Online.Count);
        var alice = result.Online.Single(o => o.UserDiscordId == Alice);
        Assert.Equal("online", alice.Status);
        var bob = result.Online.Single(o => o.UserDiscordId == Bob);
        Assert.Equal("idle", bob.Status);
        // Dave is DnD on desktop but Online on mobile -> overall "online" by priority
        // (a numeric max would wrongly pick DnD=4).
        var dave = result.Online.Single(o => o.UserDiscordId == Dave);
        Assert.Equal("online", dave.Status);
        Assert.DoesNotContain(result.Online, o => o.UserDiscordId == Carol);
        Assert.DoesNotContain(result.Online, o => o.UserDiscordId == BotUser);
    }

    // The result above is the same when EF picks the latest row with ROW_NUMBER() over all of
    // presence_events, as it does once the subquery has more than one column. Only the SQL shows it.
    [Fact]
    public async Task Get_ReadsLatestPresenceWithOneIndexProbePerUser()
    {
        var efLog = new RecordingLogger();
        await using var db = NewContext(efLog);

        await new GuildController(db).Get(default);

        var presenceQuery = Assert.Single(
            efLog.Entries, e => e.Message.Contains("Executed DbCommand") && e.Message.Contains("presence_events")).Message;
        Assert.Contains("LIMIT 1", presenceQuery);
        Assert.DoesNotContain("ROW_NUMBER", presenceQuery);
    }

    private async Task SeedAsync()
    {
        var guild = new GuildEntity { DiscordId = GuildSf, Name = "Guild", IconHash = "icon123" };
        var alice = new UserEntity { DiscordId = Alice, Username = "alice" };
        var bob = new UserEntity { DiscordId = Bob, Username = "bob" };
        var carol = new UserEntity { DiscordId = Carol, Username = "carol" };
        var bot = new UserEntity { DiscordId = BotUser, Username = "bot", IsBot = true };
        var dave = new UserEntity { DiscordId = Dave, Username = "dave" };
        _db.Guilds.Add(guild);
        _db.Users.AddRange(alice, bob, carol, bot, dave);
        await _db.SaveChangesAsync();

        _db.Channels.AddRange(
            new ChannelEntity { DiscordId = 555UL, GuildId = guild.Id, Name = "general", Type = ChannelType.Text },
            new ChannelEntity
            {
                DiscordId = 556UL,
                GuildId = guild.Id,
                Name = "gone",
                Type = ChannelType.Text,
                IsDeleted = true,
                DeletedAtUtc = DateTime.UtcNow,
            });
        _db.Members.Add(new MemberEntity { UserId = alice.Id, GuildId = guild.Id });
        _db.RawEventLogs.Add(new RawEventLogEntity
        {
            EventType = "PresenceUpdated",
            GuildDiscordId = GuildSf,
            EventJson = "{}",
            JsonSizeBytes = 2,
            ReceivedAtUtc = DateTime.UtcNow.AddDays(-3),
        });

        var t = DateTime.UtcNow;
        // Two presence rows for Alice: latest (desktop Online=1) must win over the earlier
        // Idle=2 row. Bob Idle=2; Carol Offline=0 (excluded); bot Online (excluded);
        // Dave DnD=4 on desktop but Online=1 on mobile -> "online" by priority.
        _db.PresenceEvents.AddRange(
            Presence(Alice, desktop: 2, at: t.AddMinutes(-10)),
            Presence(Alice, desktop: 1, at: t.AddMinutes(-1)),
            Presence(Bob, mobile: 2, at: t.AddMinutes(-2)),
            Presence(Carol, desktop: 0, at: t.AddMinutes(-2)),
            Presence(BotUser, desktop: 1, at: t.AddMinutes(-2)),
            Presence(Dave, desktop: 4, mobile: 1, at: t.AddMinutes(-2)));

        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private static PresenceEventEntity Presence(
        ulong user, DateTime at, int desktop = 0, int mobile = 0, int web = 0) => new PresenceEventEntity
        {
            UserDiscordId = user,
            GuildDiscordId = GuildSf,
            EventType = PresenceEventType.Updated,
            DesktopStatusAfter = desktop,
            MobileStatusAfter = mobile,
            WebStatusAfter = web,
            ReceivedAtUtc = at,
            EventTimestampUtc = at,
        };

    private DiscordDbContext NewContext(RecordingLogger? efLog = null)
    {
        var builder = new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .UseSnakeCaseNamingConvention();
        if (efLog is not null)
            builder.UseLoggerFactory(efLog.AsLoggerFactory());
        return new DiscordDbContext(builder.Options);
    }
}
