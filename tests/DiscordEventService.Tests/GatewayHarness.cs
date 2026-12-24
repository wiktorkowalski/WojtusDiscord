using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using DiscordEventService.Data;
using DiscordEventService.Infrastructure;
using DiscordEventService.Services;
using DiscordEventService.Services.Conversation;
using DiscordEventService.Services.GatewayFrames;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using DSharpPlus.Clients;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using Xunit;

namespace DiscordEventService.Tests;

// The bot's own client registration over a test database, fed with Discord's text. What DSharpPlus loses or
// changes between the gateway and a handler shows in the stored row, and a bump that changes it fails here.
internal sealed class GatewayHarness : IAsyncDisposable
{
    public const ulong GuildId = 1;
    public const ulong OwnerId = 11;
    public const ulong MemberId = 12;
    public const ulong BotId = 99;
    public const ulong TextChannelId = 21;
    public const ulong VoiceChannelId = 22;
    public const ulong StageChannelId = 23;
    public const ulong RoleId = 31;
    public const ulong EmojiId = 41;
    public const ulong StickerId = 51;

    private static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(10);

    private static readonly MethodInfo Dispatch = typeof(DiscordClient)
        .GetMethod("HandleDispatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly ServiceProvider _root;
    private readonly DiscordClient _client;
    private int _sequence;

    private readonly string _connectionString;

    private GatewayHarness(string connectionString)
    {
        _connectionString = connectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Discord:Token"] = new string('x', 60) })
            .Build();
        void AddDb(IServiceCollection services) => services.AddDbContext<DiscordDbContext>(
            o => o.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

        var services = new ServiceCollection();
        AddDb(services);
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddSingleton<IHostApplicationLifetime>(new NeverStops());
        services.AddSingleton<PresenceStatusTracker>();
        services.AddSingleton<GatewayGapTracker>();
        services.AddSingleton<GatewayFrameQueue>();
        services.AddSingleton<FrameDetails>();
        services.AddSingleton<IBackgroundJobClient>(new NoJobs());
        services.AddSingleton(sp => SchemaCatalog.Build(
            sp.CreateScope().ServiceProvider.GetRequiredService<DiscordDbContext>().Model));
        services.AddConversationFeature(configuration);
        services.AddDiscordClient(configuration, new TestHostEnvironment(), AddDb);

        _root = services.BuildServiceProvider();
        _client = _root.GetRequiredService<DiscordClient>();
    }

    // Starts as the bot does after a login: READY, then the guild with two members, three channels and one role.
    public static async Task<GatewayHarness> StartAsync(string connectionString)
    {
        var harness = new GatewayHarness(connectionString);
        await harness.SendAsync("READY", $$"""
            {"v":10,"session_id":"s","resume_gateway_url":"wss://gateway.invalid","private_channels":[],
             "user":{"id":"{{BotId}}","username":"wojtus","discriminator":"0","bot":true},
             "guilds":[{"id":"{{GuildId}}","unavailable":true}]}
            """);
        await harness.SendAsync("GUILD_CREATE", $$"""
            {"id":"{{GuildId}}","name":"Serwer","owner_id":"{{OwnerId}}","member_count":2,"presences":[],"voice_states":[],"threads":[],
             "stage_instances":[],"guild_scheduled_events":[],
             "channels":[{"id":"{{TextChannelId}}","type":0,"name":"ogólny","position":0,"topic":"temat","permission_overwrites":[]},
                         {"id":"{{VoiceChannelId}}","type":2,"name":"głos","position":1,"bitrate":64000,"user_limit":0,"permission_overwrites":[]},
                         {"id":"{{StageChannelId}}","type":13,"name":"scena","position":2,"permission_overwrites":[]}],
             "roles":[{"id":"{{GuildId}}","name":"@everyone","permissions":"1024","position":0,"color":0,"colors":{"primary_color":0} },
                      {"id":"{{RoleId}}","name":"rola","permissions":"8","position":1,"color":255,"colors":{"primary_color":255} }],
             "emojis":[{"id":"{{EmojiId}}","name":"wojak","animated":false,"available":true}],
             "stickers":[{"id":"{{StickerId}}","name":"naklejka","tags":"x","type":2,"format_type":1,"available":true,"guild_id":"{{GuildId}}"}],
             "members":[{"user":{"id":"{{OwnerId}}","username":"vicio","discriminator":"0"},"roles":[],"joined_at":"2026-01-01T00:00:00Z"},
                        {"user":{"id":"{{MemberId}}","username":"ola","discriminator":"0","avatar":"a1"},"roles":[],"joined_at":"2026-01-02T00:00:00Z"}]}
            """);
        await harness.StoredAsync(db => db.Channels.Where(c => c.DiscordId == StageChannelId));
        await harness.StoredAsync(db => db.Roles.Where(r => r.DiscordId == RoleId));
        return harness;
    }

    // data is the "d" of the frame, as Discord documents it.
    public async Task SendAsync(string eventName, string data)
    {
        var frame = $$"""{"op":0,"s":{{++_sequence}},"t":"{{eventName}}","d":{{data}}}""";
        _root.GetRequiredService<FrameDetails>().Record(Encoding.UTF8.GetBytes(frame)); // RecordingTransportService
        var payload = JsonConvert.DeserializeObject(frame, Dispatch.GetParameters()[0].ParameterType);
        await (Task)Dispatch.Invoke(_client, [payload])!;
    }

    // For handlers that no frame of this client reaches. DSharpPlus raises GuildDownloadCompleted itself, once per process.
    // It never raises SocketClosed (see GatewayGapTracker), so that test covers only the handler, not a real disconnect.
    private async Task RaiseAsync<T>(object?[] arguments, params (string Property, object Value)[] values) where T : DiscordEventArgs
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var args = (T)Activator.CreateInstance(typeof(T), flags, binder: null, arguments, culture: null)!;
        foreach (var (property, value) in values)
            typeof(T).GetProperty(property)!.SetValue(args, value);

        var dispatcher = (IEventDispatcher)typeof(DiscordClient).GetField("dispatcher", flags)!.GetValue(_client)!;
        await dispatcher.DispatchAsync(_client, args);
    }

    public Task CloseSocketAsync() => RaiseAsync<SocketClosedEventArgs>(
        [], (nameof(SocketClosedEventArgs.CloseCode), 4000), (nameof(SocketClosedEventArgs.CloseMessage), "test"));

    // The orchestrator of a client that never connected reports no ready shard, so the last GUILD_CREATE does not raise it.
    // No guilds: the handler starts a quick sync for each one, and that calls Discord's REST API.
    public Task CompleteGuildDownloadAsync() =>
        RaiseAsync<GuildDownloadCompletedEventArgs>([new Dictionary<ulong, DiscordGuild>()]);

    // DSharpPlus does not await its handlers, so the row comes a moment later. Exactly one row must match.
    public async Task<T> StoredAsync<T>(Func<DiscordDbContext, IQueryable<T>> query) =>
        Assert.Single(await StoredManyAsync(query, count: 1));

    public async Task<List<T>> StoredManyAsync<T>(Func<DiscordDbContext, IQueryable<T>> query, int count)
    {
        var deadline = DateTime.UtcNow + StoreTimeout;
        while (true)
        {
            using var scope = _root.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            var rows = await query(db).ToListAsync();
            if (rows.Count >= count)
                return rows;

            // Assert.Empty cuts the text off before the cause.
            var failures = await db.FailedEvents.Select(f => f.EventType + ": " + f.ExceptionMessage + "\n" + f.StackTrace).ToListAsync();
            Assert.True(failures.Count == 0, string.Join("\n", failures));
            Assert.True(DateTime.UtcNow < deadline, $"{rows.Count} of {count} rows of {typeof(T).Name} after {StoreTimeout}");
            await Task.Delay(25);
        }
    }

    // Without regard to the order of the keys, which jsonb does not keep.
    public static void AssertJson(string expected, string? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual ?? "null")), actual);

    public DiscordDbContext NewContext() => new(new DbContextOptionsBuilder<DiscordDbContext>()
        .UseNpgsql(_connectionString).UseSnakeCaseNamingConvention().Options);

    // The client is not disposed: disposing one that never connected throws inside DSharpPlus.
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed class NoJobs : IBackgroundJobClient
    {
        public string Create(Job job, IState state) => "1";
        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }

    private sealed class NeverStops : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
