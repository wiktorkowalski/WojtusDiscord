using System.Reflection;
using System.Text.Json;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services;
using DiscordEventService.Services.GatewayFrames;
using DiscordEventService.Services.EventHandlers;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json.Linq;
using Xunit;

namespace DiscordEventService.Tests;

// Sends gateway payloads through the real DSharpPlus dispatch, because the lost data was lost in the
// objects that DSharpPlus hands to the handler. A bump that changes them must fail here.
public sealed class PresenceUpdateTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const ulong UserId = 170921674840080384;
    private const string Factorio = """{"name":"Factorio","type":0,"application_id":"427520","details":"Nauvis","state":"W grze","assets":{"large_image":"1234","large_text":"Fabryka"}}""";

    private static readonly MethodInfo Dispatch = typeof(DiscordClient)
        .GetMethod("OnPresenceUpdateEventAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private DiscordClient _client = null!;
    private DiscordDbContext _db = null!;
    private int _sent;

    public async Task InitializeAsync()
    {
        _db = new DiscordDbContext(new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention().Options);
        await _db.Database.MigrateAsync();
        await _db.PresenceEvents.ExecuteDeleteAsync();
        await _db.Activities.ExecuteDeleteAsync();

        _client = DiscordClientBuilder.CreateDefault("MTIz.dummy.token", DiscordIntents.All)
            .ConfigureServices(services =>
            {
                services.AddDbContext<DiscordDbContext>(o => o.UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention());
                services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
                services.AddScoped<RawEventLogService>();
                services.AddScoped<FailedEventService>();
                services.AddScoped<UserService>();
                services.AddSingleton<EventPipeline>();
                services.AddSingleton<PresenceStatusTracker>();
                services.AddMemoryCache();
                services.AddSingleton<FrameDetails>();
            })
            .ConfigureEventHandlers(b => b.AddEventHandlers<PresenceEventHandler>(ServiceLifetime.Scoped))
            .Build();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task PresenceUpdated_StoresAClosedDeviceAndOffline()
    {
        await SendAsync("online", """{"desktop":"online","mobile":"idle"}""");
        await SendAsync("online", """{"mobile":"idle"}""");
        await SendAsync("offline", "{}");
        await SendAsync("dnd", """{"web":"dnd"}""");

        var rows = await _db.PresenceEvents.OrderBy(p => p.ReceivedAtUtc).ToListAsync();

        Assert.Equal([new(1, 2, 0), new(0, 2, 0), new(0, 0, 0), new(0, 0, 4)], rows.Select(After));
        Assert.Equal([new(0, 0, 0), new(1, 2, 0), new(0, 2, 0), new(0, 0, 0)], rows.Select(Before));
    }

    [Fact]
    public async Task PresenceUpdated_StoresOneRowPerSong()
    {
        await SendAsync("online", """{"desktop":"online"}""");
        await SendAsync("online", """{"desktop":"online"}""", Song("Małomiasteczkowy", "Dawid Podsiadło"));
        await SendAsync("online", """{"desktop":"online"}""", Song("Małomiasteczkowy", "Dawid Podsiadło"));
        await SendAsync("online", """{"desktop":"online"}""", Song("Początek", "Męskie Granie Orkiestra; Kortez"));
        await SendAsync("online", """{"desktop":"online"}""");

        var songs = await _db.Activities.OrderBy(a => a.FirstSeenAtUtc).ToListAsync();

        Assert.Equal(["Małomiasteczkowy", "Początek"], songs.Select(s => s.SpotifySongTitle));
        Assert.All(songs, s => Assert.False(s.IsActive));
        // Contiguous, so /api/stats/behavior/top-activities counts one session.
        Assert.Equal(songs[0].EndedAtUtc, songs[1].FirstSeenAtUtc);
        Assert.Equal(["Męskie Granie Orkiestra", "Kortez"], JsonSerializer.Deserialize<string[]>(songs[1].SpotifyArtistsJson!)!);
        Assert.Equal("Album", songs[1].SpotifyAlbumTitle);
        Assert.Equal("https://i.scdn.co/image/ab67616d", songs[1].SpotifyAlbumArtUrl);
        Assert.NotNull(songs[1].SpotifyTrackEndUtc);
    }

    [Fact]
    public async Task PresenceUpdated_StoresGameDetailsAndCustomStatusText()
    {
        await SendAsync("online", """{"desktop":"online"}""");
        await SendAsync("online", """{"desktop":"online"}""", Factorio,
            """{"name":"Custom Status","type":4,"state":"praca","emoji":{"id":"555","name":"kawa"}}""");

        var activities = await _db.Activities.OrderBy(a => a.ActivityType).ToListAsync();
        var lastJson = await _db.PresenceEvents.OrderByDescending(p => p.ReceivedAtUtc)
            .Select(p => p.ActivitiesAfterJson).FirstAsync();

        Assert.Equal(("Nauvis", "W grze", 427520UL, "Fabryka"),
            (activities[0].Details, activities[0].State, activities[0].ApplicationId, activities[0].LargeImageText));
        Assert.Equal(("praca", 555UL, "kawa"),
            (activities[1].State, activities[1].CustomStatusEmojiId, activities[1].CustomStatusEmojiName));
        var game = JsonDocument.Parse(lastJson!).RootElement[0];
        Assert.Equal(("Factorio", 0, "Nauvis"),
            (game.GetProperty("name").GetString(), game.GetProperty("type").GetInt32(), game.GetProperty("details").GetString()));
    }

    [Fact]
    public async Task PresenceUpdated_EndsAnActivityThatMissedItsStopWhenItWasLastSeen()
    {
        await SendAsync("online", """{"desktop":"online"}""");
        await SendAsync("online", """{"desktop":"online"}""", Factorio);
        var lastSeen = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        await _db.Activities.ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Name, "Dawna gra")
            .SetProperty(a => a.FirstSeenAtUtc, lastSeen.AddHours(-1))
            .SetProperty(a => a.LastSeenAtUtc, lastSeen));

        await SendAsync("online", """{"desktop":"online"}""", Factorio);

        var stale = await _db.Activities.SingleAsync(a => a.Name == "Dawna gra");
        Assert.Equal((false, lastSeen), (stale.IsActive, stale.EndedAtUtc));
        Assert.True((await _db.Activities.SingleAsync(a => a.Name == "Factorio")).IsActive);
    }

    // Discord promises only the id of the user, and an image can come without its application.
    [Fact]
    public async Task PresenceUpdated_StoresAPartialUserAndAnImageWithoutAnApplication()
    {
        const ulong Stranger = 170921674840080999;
        const string PartialUser = """{"id":"170921674840080999"}""";
        // DSharpPlus drops the activities of the first event of a user it does not know.
        await SendAsUserAsync(PartialUser, "online", """{"desktop":"online"}""");
        await SendAsUserAsync(PartialUser, "online", """{"desktop":"online"}""",
            """{"name":"Gra","type":0,"assets":{"large_image":"1234"},"buttons":["A\u0000B"]}""");

        var row = await _db.PresenceEvents.OrderByDescending(p => p.ReceivedAtUtc).FirstAsync();
        var game = JsonDocument.Parse(row.ActivitiesAfterJson!).RootElement[0];

        Assert.Equal(Stranger, row.UserDiscordId);
        Assert.Equal("Gra", game.GetProperty("name").GetString());
        Assert.Equal("AB", game.GetProperty("buttons")[0].GetString());
        Assert.False(await _db.Activities.AnyAsync());
    }

    // A console player is online with no desktop, mobile or web client, and the game goes on.
    [Fact]
    public async Task PresenceUpdated_OnlineWithoutAKnownDevice_IsNotOffline()
    {
        await SendAsync("online", """{"embedded":"online"}""");
        await SendAsync("online", """{"embedded":"online"}""", Factorio);

        Assert.True((await _db.Activities.SingleAsync()).IsActive);
    }

    private static DeviceStatuses After(PresenceEventEntity p) => new(p.DesktopStatusAfter, p.MobileStatusAfter, p.WebStatusAfter);

    private static DeviceStatuses Before(PresenceEventEntity p) => new(p.DesktopStatusBefore, p.MobileStatusBefore, p.WebStatusBefore);

    private static string Song(string title, string artists) =>
        $$$"""{"name":"Spotify","type":2,"details":"{{{title}}}","state":"{{{artists}}}","assets":{"large_image":"spotify:ab67616d","large_text":"Album"},"timestamps":{"start":1766000000000,"end":1766000213000}}""";

    private Task SendAsync(string status, string clientStatus, params string[] activities) =>
        SendAsUserAsync($$"""{"id":"{{UserId}}","username":"vicio","discriminator":"0"}""", status, clientStatus, activities);

    private async Task SendAsUserAsync(string user, string status, string clientStatus, params string[] activities)
    {
        var payload = JObject.Parse($$"""
            {"user":{{user}},"status":"{{status}}",
             "client_status":{{clientStatus}},"activities":[{{string.Join(',', activities)}}]}
            """);
        await (Task)Dispatch.Invoke(_client, [payload, (JObject)payload["user"]!])!;

        // DSharpPlus does not await its handlers.
        _sent++;
        for (var i = 0; i < 100 && await StoredAsync() < _sent; i++)
            await Task.Delay(50);
        Assert.Empty(await _db.FailedEvents.Select(f => f.ExceptionMessage).ToListAsync());
        _db.ChangeTracker.Clear();
        Assert.Equal(_sent, await StoredAsync());
    }

    private Task<int> StoredAsync() => _db.PresenceEvents.CountAsync();
}
