using System.Diagnostics;
using DiscordEventService.Configuration;
using DiscordEventService.Data;
using DiscordEventService.Endpoints;
using DiscordEventService.Infrastructure;
using DiscordEventService.Infrastructure.Auth;
using DiscordEventService.Jobs;
using DiscordEventService.Services;
using DiscordEventService.Services.Conversation;
using DiscordEventService.Services.GatewayFrames;
using DiscordEventService.Services.MemeIndexing;
using DiscordEventService.Services.Wrapped;
using DotNetEnv;
using DSharpPlus;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Extensions.Logging;

// #350: pin the boot instant before anything else runs, so a downtime row closed during
// StartAsync sorts after it. BootClock explains why the first read must happen here.
BootClock.Touch();

// Load .env from repo root (two levels up from project directory)
var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var envPath = Path.Combine(repoRoot, ".env");
if (File.Exists(envPath)) Env.Load(envPath);

var builder = WebApplication.CreateBuilder(args);

// JSON lines on stdout (JsonConsoleLog); the DSharpPlus child container writes through the same
// static logger. AddProvider, not AddSerilog: that adds a Trace rule for its provider, which outranks
// every Logging:LogLevel entry. Log events by level for /metrics; the child container registers its own copy.
Log.Logger = JsonConsoleLog.Create();
// A crash before or outside the host (the 2026-11-07 wrong-password boot loop) lands as one JSON line too.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception, the process exits");
    Log.CloseAndFlush();
};
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new SerilogLoggerProvider(dispose: true));
builder.Logging.AddProvider(new LogEventCounterProvider());

// Fail fast on DI misconfigurations: ValidateOnBuild constructs every
// registered service at host build time so missing/unresolvable dependencies
// surface immediately, not when the dependent path first fires at runtime.
// ValidateScopes catches captive-dependency mistakes (singleton consuming
// scoped); kept dev-only because of per-resolution overhead.
builder.Host.UseDefaultServiceProvider(opts =>
{
    opts.ValidateOnBuild = true;
    opts.ValidateScopes = builder.Environment.IsDevelopment();
});

builder.Services.AddOptions<DatabaseOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseOptions.SectionName));

builder.Services.AddOptions<DiscordOptions>()
    .Bind(builder.Configuration.GetSection(DiscordOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<HealthCheckOptions>()
    .Bind(builder.Configuration.GetSection(HealthCheckOptions.SectionName));

// Meme indexing (#218): both intentionally boot-safe when unconfigured — the
// benchmark/indexing endpoints reject with 400 instead of failing startup.
// OPENROUTER_API_KEY (the ecosystem-conventional name) is accepted as a
// fallback for OpenRouter__ApiKey.
// The one startup failure is a ReasoningEffort that is set but unknown (#366):
// OpenRouter would answer 400 on every image and the run would mark each row Failed.
builder.Services.AddOptions<OpenRouterOptions>()
    .Bind(builder.Configuration.GetSection(OpenRouterOptions.SectionName))
    .PostConfigure(options =>
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey))
            options.ApiKey = builder.Configuration["OPENROUTER_API_KEY"];
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<MemeIndexOptions>()
    .Bind(builder.Configuration.GetSection(MemeIndexOptions.SectionName));

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required");

// Database with connection resiliency and snake_case naming; registered identically
// in the root container and the DSharpPlus child container.
const int dbMaxRetryCount = 3;
var dbMaxRetryDelay = TimeSpan.FromSeconds(5);

void AddDiscordDbContext(IServiceCollection services) =>
    services.AddDbContext<DiscordDbContext>(options =>
        options.UseNpgsql(
            connectionString,
            npgsqlOptions => npgsqlOptions.EnableRetryOnFailure(
                maxRetryCount: dbMaxRetryCount,
                maxRetryDelay: dbMaxRetryDelay,
                errorCodesToAdd: null))
        .UseSnakeCaseNamingConvention());

AddDiscordDbContext(builder.Services);

// Discord Client with services configured for DI: child container, event-handler
// roster and slash commands live in DiscordClientRegistration.
builder.Services.AddDiscordClient(builder.Configuration, builder.Environment, AddDiscordDbContext);

// Order is load-bearing: DiscordHostedService.StartAsync runs SettlePriorSessionAsync
// (against the stale last_heartbeat_utc) before HeartbeatBackgroundService can write
// a fresh tick that would mask the gap. Do not reorder.
builder.Services.AddSingleton<GatewayWatchdog>();
// Before DiscordHostedService: hosted services stop in reverse order, so the gateway closes first and
// the writer then stores the last frames.
builder.Services.AddSingleton<GatewayFrameQueue>();
builder.Services.AddHostedService<GatewayFrameWriter>();
builder.Services.AddHostedService<DiscordHostedService>();
builder.Services.AddHostedService<HeartbeatBackgroundService>();

// Memory cache for throttling
builder.Services.AddMemoryCache();

// Shared services (registered in both the root and DSharpPlus child containers)
builder.Services.AddSingleton<PresenceStatusTracker>();
builder.Services.AddSingleton<GatewayGapTracker>();
builder.Services.AddSingleton<FrameDetails>();
builder.Services.AddCoreServices();

// Root-only services (backfill/ops paths; event handlers don't resolve these)
builder.Services.AddScoped<OrphanReplayService>();
builder.Services.AddScoped<ThreadChannelBackfillService>();
builder.Services.AddScoped<MemberRoleSnapshotBackfillService>();
builder.Services.AddScoped<MessageMentionsBackfillService>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<DiscordDbContext>();

// Metrics for the Prometheus scrape (always on) and traces for Langfuse and Tempo (each only
// when configured).
builder.Services.AddBotTelemetry(builder.Configuration, builder.Environment);

// #193: /health reports the deployed commit + runtime state; resolved once, immutable.
builder.Services.AddSingleton(BuildInfo.FromEntryAssembly());

// Dashboard read API (MVC controllers under Controllers/). Controllers are
// auto-discovered by MapControllers(); no per-controller registration needed.
// Snowflakes serialize as strings (JS number precision) for the whole API.
builder.Services.AddControllers()
    .AddJsonOptions(o => DashboardJson.Configure(o.JsonSerializerOptions));

// Startup-cached whitelist of explorable tables/columns for the generic explorer,
// built from the EF model. Constructing a DbContext to read its Model needs no DB
// connection, so this is safe at DI-validation time.
builder.Services.AddSingleton(sp =>
{
    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
    return SchemaCatalog.Build(db.Model);
});

// Discord OAuth gate of the dashboard, /api and /hangfire (#339). Throws on a bad Auth section.
builder.Services.AddDashboardAuth(builder.Configuration, builder.Environment);
// The login cookie is signed with the Data Protection key ring. Its default folder lives in the
// container, so every deploy would make new keys and log everybody out: keep the keys in the database.
builder.Services.AddDataProtection().PersistKeysToDbContext<DiscordDbContext>();

builder.Services.AddHttpClient();
builder.Services.AddHealthCheckWebhookClient();
builder.Services.AddScoped<HealthCheckJob>();

// Meme indexing (#219): OpenRouter vision calls + Discord CDN image downloads.
var openRouterTimeout = TimeSpan.FromMinutes(2);
var memeDownloadTimeout = TimeSpan.FromMinutes(1);
var urlRefreshTimeout = TimeSpan.FromSeconds(30);

builder.Services.AddHttpClient(OpenRouterClient.HttpClientName)
    .ConfigureHttpClient((sp, client) =>
    {
        var openRouter = sp.GetRequiredService<IOptions<OpenRouterOptions>>().Value;
        client.BaseAddress = new Uri(openRouter.BaseUrl.TrimEnd('/') + "/");
        client.Timeout = openRouterTimeout;
    });

builder.Services.AddHttpClient(MemeBenchmarkJob.DownloadHttpClientName)
    .ConfigureHttpClient((sp, client) =>
    {
        client.Timeout = memeDownloadTimeout;
        // Hard cap on buffering: attachments whose metadata lied small still
        // can't pull an unbounded body into memory (#293).
        client.MaxResponseContentBufferSize =
            sp.GetRequiredService<IOptions<MemeIndexOptions>>().Value.MaxImageBytes;
    });

builder.Services.AddHttpClient(AttachmentUrlRefreshService.HttpClientName)
    .ConfigureHttpClient(client =>
    {
        client.BaseAddress = new Uri("https://discord.com/api/v10/");
        client.Timeout = urlRefreshTimeout;
        // An answer holds at most 50 signed URLs: no reason to buffer more (#395).
        client.MaxResponseContentBufferSize = 1024 * 1024;
    });

builder.Services.AddScoped<OpenRouterClient>();
builder.Services.AddScoped<MemeSampleService>();
builder.Services.AddScoped<IMemeIndexSummaryReader, MemeIndexSummaryReader>();
builder.Services.AddScoped<AttachmentUrlRefreshService>();
builder.Services.AddSingleton<MemeDashboardLimits>();
builder.Services.AddScoped<IMemeStatsReader, MemeStatsReader>();
builder.Services.AddScoped<IMemeThumbnailResolver, MemeThumbnailResolver>();
builder.Services.AddScoped<MemeAttachmentIndexer>();
builder.Services.AddScoped<MemeAnnotationImportService>();
builder.Services.AddScoped<MemeBenchmarkJob>();
builder.Services.AddScoped<MemeIndexingJob>();
builder.Services.AddScoped<MemeIndexSweepJob>();

// Wojtuś Wrapped: one in-memory load of the guild's history, shared by every request (WrappedService).
builder.Services.AddScoped<WrappedDatasetLoader>();
builder.Services.AddSingleton<IWrappedService, WrappedService>();

// Conversational assistant (#238, ADR-0006, ADR-0007): the MEAI IChatClient over the Claude API.
// Registers the singleton chat client in the root container; the
// DSharpPlus child container forwards to it (ConversationRegistration). ConversationService
// is a shared scoped service (CoreServiceTypes); the handler lives in DiscordClientRegistration.
builder.Services.AddConversationFeature(builder.Configuration);

// Hangfire. With a fixed InvisibilityTimeout a job outliving it gets presumed
// dead, re-queued, and the original execution cancelled — observed live on the
// 28-min meme benchmark (#219), restarting it from scratch in a pay-per-run
// loop. Sliding mode instead heartbeats the fetched timestamp while the worker
// is alive, so arbitrarily long jobs (full-corpus indexing, #221) are safe and
// the timeout only governs how fast a genuinely crashed worker's job is
// re-picked. Sliding requires the storage background processes — incompatible
// with BackgroundJobServerOptions.IsLightweightServer.
var hangfireInvisibilityTimeout = TimeSpan.FromMinutes(15);
const int hangfireWorkerCount = 2;

builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(
        options => options.UseNpgsqlConnection(connectionString),
        new Hangfire.PostgreSql.PostgreSqlStorageOptions
        {
            UseSlidingInvisibilityTimeout = true,
            InvisibilityTimeout = hangfireInvisibilityTimeout
        }));

builder.Services.AddHangfireServer(options =>
{
    options.WorkerCount = hangfireWorkerCount;
    options.Queues = ["backfill", "default"];
});

// The Hangfire gauges on /metrics. JobStorage comes from DI: JobStorage.Current is null
// until app.Run().
builder.Services.AddHostedService<HangfireStatisticsService>();

builder.Services.AddScoped<BackfillJobExecutor>();
builder.Services.AddScoped<RolesBackfillJob>();
builder.Services.AddScoped<EmojisBackfillJob>();
builder.Services.AddScoped<StickersBackfillJob>();
builder.Services.AddScoped<ChannelsBackfillJob>();
builder.Services.AddScoped<MembersBackfillJob>();
builder.Services.AddScoped<MessagesBackfillJob>();
builder.Services.AddScoped<ReactionsBackfillJob>();
builder.Services.AddScoped<PeriodicFullBackfillJob>();
builder.Services.AddSingleton<StartupBackfillSweep>();

var app = builder.Build();

// Validate the DSharpPlus child DI container by resolving each service that
// event handlers depend on. The root container's ValidateOnBuild can't reach
// the child container's IServiceProvider, so we do it explicitly here. Throws
// at startup (before app.Run()) if anything is missing or misregistered.
{
    var discordClient = app.Services.GetRequiredService<DiscordClient>();
    // §6: hand the built client to the accessor before anything uses it (handlers fire only after
    // app.Run). The action services read it from here instead of resolving DiscordClient out of the
    // child container, which would re-enter the client's own construction and deadlock boot.
    var discordClientAccessor = app.Services.GetRequiredService<DiscordClientAccessor>();
    discordClientAccessor.Client = discordClient;

    // The sources of the gateway and build gauges. The gateway one reads the same in-memory
    // state as /health.
    BotMetrics.SetBuildInfo(app.Services.GetRequiredService<BuildInfo>());
    BotMetrics.SetGatewayStateReader(() => HealthResponseWriter.ReadGatewayState(discordClientAccessor));
    // Memory only: the voice states of the gateway cache. BotMetrics guards the read.
    BotMetrics.SetVoiceMemberReader(() => discordClient.Guilds.Sum(
        guild => guild.Value.VoiceStates.Count(state => state.Value.ChannelId is not null)));
    StartupValidator.ValidateChildContainer(
        discordClient.ServiceProvider,
        app.Services.GetRequiredService<ILogger<Program>>());
}

// VALIDATE_AND_EXIT=1 short-circuits startup right after DI validation.
// Useful as a CI/local smoke test to confirm registrations are correct
// without booting the bot.
if (Environment.GetEnvironmentVariable("VALIDATE_AND_EXIT") == "1")
{
    app.Services.GetRequiredService<ILogger<Program>>()
        .LogInformation("VALIDATE_AND_EXIT=1 set, exiting after DI validation.");
    return;
}

var dbOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
if (dbOptions.AutoMigrate)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
    var migrateStartedAt = Stopwatch.GetTimestamp();
    await db.Database.MigrateAsync();
    BotMetrics.BootPhaseFinished("migrate", Stopwatch.GetElapsedTime(migrateStartedAt));
}

// #460: what query_database hides comes from config, so write it on every boot, after the migration
// that creates its tables.
using (var scope = app.Services.CreateScope())
{
    await QuerySandboxSettingsWriter.ApplyAsync(
        scope.ServiceProvider.GetRequiredService<DiscordDbContext>(),
        app.Services.GetRequiredService<IOptions<ConversationOptions>>().Value.QueryDatabase,
        app.Services.GetRequiredService<ILogger<Program>>(),
        CancellationToken.None);
}

// #288: must run before app.Run() starts the Hangfire server, so dead chain jobs are deleted
// before any worker can re-fetch them.
var sweepStartedAt = Stopwatch.GetTimestamp();
await app.Services.GetRequiredService<StartupBackfillSweep>().SweepAsync();
BotMetrics.BootPhaseFinished("backfill_sweep", Stopwatch.GetElapsedTime(sweepStartedAt));

// Serve the bundled dashboard SPA (Vite build output in wwwroot). Must precede
// the route-mapping below; the SPA fallback is registered LAST so it never
// swallows /api, /health, /metrics, or /hangfire.
app.UseForwardedHeaders();
app.UseDefaultFiles();
// index.html names the hashed chunks of one build, so the browser must ask for it every time.
var shellFiles = new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name == "index.html")
            ctx.Context.Response.Headers.CacheControl = "no-cache";
    }
};
app.UseStaticFiles(shellFiles);

// One Information line per request to the API, with the trace id. After the static files (they
// answer before this runs) and inside the request activity.
app.UseMiddleware<RequestLogMiddleware>();

// Static files above stay public (SPA shell + /assets); everything mapped below needs Member
// unless it says otherwise.
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();

app.MapControllers();

// #193: structured JSON with build/version + runtime diagnostics instead of the bare
// "Healthy" text; same pipeline, so the Docker HEALTHCHECK's status-code contract holds.
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = HealthResponseWriter.WriteAsync,
}).AllowAnonymous();

// Prometheus scrape of the meters registered in AddBotTelemetry. Anonymous for the scrape over
// the observability network; the public Traefik route excludes it.
app.MapPrometheusScrapingEndpoint().AllowAnonymous();

app.MapHangfireDashboard("/hangfire", new DashboardOptions { Authorization = [new EndpointAuthorizedDashboardFilter()] })
    .RequireAuthorization(DashboardAuth.HangfireAdminPolicy);

// Weekly full backfill safety net — catches anything reconnect-backfill misses
// due to its windowed semantics. See #124 postmortem.
RecurringJob.AddOrUpdate<PeriodicFullBackfillJob>(
    "periodic-full-backfill",
    j => j.ExecuteAsync(),
    "0 3 * * 0"); // Sundays 03:00 UTC

RecurringJob.AddOrUpdate<HealthCheckJob>(
    "health-check",
    // Hangfire swaps CancellationToken.None for the real shutdown token at execution.
    j => j.ExecuteAsync(CancellationToken.None),
    "*/5 * * * *"); // Every 5 minutes

// Weekly meme-index healing sweep (#222) — indexes attachments the live
// MessageCreated path missed (downtime, enqueue failures) and retries Failed
// rows under the attempt cap. After the 03:00 full backfill so messages it
// recovers are already in the DB. No-op while meme indexing is unconfigured.
RecurringJob.AddOrUpdate<MemeIndexSweepJob>(
    "meme-index-sweep",
    j => j.ExecuteAsync(CancellationToken.None),
    "0 5 * * 0"); // Sundays 05:00 UTC

app.MapBackfillEndpoints();

app.MapOpsEndpoints();

app.MapMemeBenchmarkEndpoints();
app.MapMemeIndexEndpoints();
app.MapMemeAnnotationImportEndpoints();

// SPA fallback — LAST so it only catches client-side routes (any non-/api,
// non-/health, non-/metrics, non-/hangfire GET) and serves index.html for deep links.
// A mapped endpoint wins over this catch-all, so /metrics never answers with index.html.
app.MapFallbackToFile("index.html", shellFiles).AllowAnonymous();

app.Run();
