using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using DiscordEventService.Configuration;
using DiscordEventService.Controllers;
using DiscordEventService.Dtos;
using DiscordEventService.Infrastructure;
using DiscordEventService.Infrastructure.Auth;
using DiscordEventService.Services.Wrapped;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DiscordEventService.Tests;

// Who gets into Wojtuś Wrapped: the real WrappedController behind the real policies, in Discord
// mode, with a story service that only records what it was asked for. The service answers "no
// such story", so 404 means the request got past the gate and 403 means it did not.
public sealed class WrappedAccessTests
{
    private const ulong AdminId = 100;
    private const ulong MemberId = 200;
    private const ulong OtherMemberId = 201;
    private const ulong OutsiderId = 300;
    private const string OpsKey = "test-ops-key-0123456789";
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task BeforeThePremiere_OnlyAnAdminGetsIn()
    {
        await using var host = await StartAsync();
        var member = await host.SignInAsync(MemberId, member: true);
        var admin = await host.SignInAsync(AdminId, member: false);

        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusAsync("/api/wrapped"));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", member));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped/2026", member));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", member));
        Assert.Empty(host.Wrapped.Asked);

        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync("/api/wrapped", admin));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync("/api/wrapped/2026", admin));
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync("/api/wrapped", bearer: OpsKey));

        // A member is not even told that the feature exists.
        Assert.Empty(await host.FeaturesAsync(member));
        Assert.Equal(["wrapped"], await host.FeaturesAsync(admin));
    }

    [Fact]
    public async Task APremiereStillAhead_KeepsMembersOut_AndOpensAtItsMinute()
    {
        await using var host = await StartAsync(premiere: Now.AddHours(1));
        var member = await host.SignInAsync(MemberId, member: true);
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", member));
        Assert.Empty(await host.FeaturesAsync(member));

        host.Time.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", member));

        // No restart in between: the premiere is read from the clock on every request.
        host.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync("/api/wrapped", member));
        Assert.Equal(["wrapped"], await host.FeaturesAsync(member));
    }

    [Fact]
    public async Task AfterThePremiere_AMemberOpensTheServerStoryAndOnlyTheirOwn()
    {
        await using var host = await StartAsync(premiere: Now.AddDays(-1));
        var member = await host.SignInAsync(MemberId, member: true);

        var access = await host.AccessAsync(member);
        Assert.True(access.OpenToMembers);
        Assert.False(access.SeesEveryone);

        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync("/api/wrapped/2026", member));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", member));
        Assert.Equal(["server:2026", $"personal:2026:{MemberId}"], host.Wrapped.Asked);

        // Somebody else's story, and an id nobody has: the same answer, and the service is not asked.
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{OtherMemberId}", member));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped/2026/members/999999", member));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/all/members/{AdminId}", member));
        Assert.Equal(2, host.Wrapped.Asked.Count);
    }

    [Fact]
    public async Task AfterThePremiere_SomebodyFromOutsideTheGuildStaysOut()
    {
        await using var host = await StartAsync(premiere: Now.AddDays(-1));
        var outsider = await host.SignInAsync(OutsiderId, member: false);

        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", outsider));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped/2026", outsider));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{OutsiderId}", outsider));
        Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusAsync("/api/wrapped/2026"));
        Assert.Empty(host.Wrapped.Asked);
        Assert.Empty(await host.FeaturesAsync(outsider));
    }

    [Fact]
    public async Task AMemberWhoLeftTheGuild_LosesWrappedWithTheRest()
    {
        var checker = new FakeChecker();
        await using var host = await StartAsync(premiere: Now.AddDays(-1), checker: checker);
        var stale = await host.SignInAsync(MemberId, member: true, checkedAt: DateTimeOffset.UtcNow.AddHours(-2));

        checker.Status = MembershipStatus.NotMember;
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", stale));
        Assert.Empty(host.Wrapped.Asked);
    }

    [Fact]
    public async Task UntilThePremiere_AnAdminOpensAnybodysStory()
    {
        await using var host = await StartAsync();
        var admin = await host.SignInAsync(AdminId, member: true);

        var access = await host.AccessAsync(admin);
        Assert.False(access.OpenToMembers);
        Assert.True(access.SeesEveryone);
        Assert.False(access.OwnerOnly);

        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", admin));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", bearer: OpsKey));
        Assert.Equal([$"personal:2026:{MemberId}", $"personal:2026:{MemberId}"], host.Wrapped.Asked);
    }

    // Nobody has to remember a second switch: the premiere itself ends the admin's preview.
    [Fact]
    public async Task FromThePremiereOn_APersonalStoryIsItsOwnersOnly_AdminsIncluded()
    {
        await using var host = await StartAsync(premiere: Now.AddMinutes(1));
        var admin = await host.SignInAsync(AdminId, member: true);
        var member = await host.SignInAsync(MemberId, member: true);
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", admin));

        host.Time.Advance(TimeSpan.FromMinutes(1));

        var access = await host.AccessAsync(admin);
        Assert.True(access.OpenToMembers);
        Assert.False(access.SeesEveryone);
        Assert.True(access.OwnerOnly);
        Assert.True((await host.AccessAsync(member)).OwnerOnly);

        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", admin));
        // The ops key is an admin with no account: no story is its own.
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", bearer: OpsKey));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{AdminId}", admin));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", member));
        Assert.Equal([$"personal:2026:{MemberId}", $"personal:2026:{AdminId}", $"personal:2026:{MemberId}"], host.Wrapped.Asked);
    }

    [Fact]
    public async Task ThePreviewKeptOn_OutlivesThePremiere_ForAdminsOnly()
    {
        await using var host = await StartAsync(premiere: Now.AddDays(-1), adminPreview: true);
        var admin = await host.SignInAsync(AdminId, member: true);
        var member = await host.SignInAsync(MemberId, member: true);

        Assert.True((await host.AccessAsync(admin)).SeesEveryone);
        var access = await host.AccessAsync(member);
        Assert.False(access.SeesEveryone);
        // A member must not be promised that nobody else can look.
        Assert.False(access.OwnerOnly);

        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", admin));
        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{OtherMemberId}", member));
        Assert.Equal([$"personal:2026:{MemberId}"], host.Wrapped.Asked);
    }

    [Fact]
    public async Task ThePreviewSwitchedOff_HoldsBeforeThePremiereToo()
    {
        await using var host = await StartAsync(adminPreview: false);
        var admin = await host.SignInAsync(AdminId, member: true);

        var access = await host.AccessAsync(admin);
        Assert.False(access.OpenToMembers);
        Assert.False(access.SeesEveryone);
        Assert.True(access.OwnerOnly);

        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync($"/api/wrapped/2026/members/{MemberId}", admin));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync($"/api/wrapped/2026/members/{AdminId}", admin));
        Assert.Equal([$"personal:2026:{AdminId}"], host.Wrapped.Asked);
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("20.12.2026 19:00")]
    [InlineData("12/20/2026 19:00")]
    public async Task APremiereThatIsNoMoment_StopsTheStart(string premiere)
    {
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await StartAsync(rawPremiere: premiere);
        });
        Assert.NotNull(error);
        Assert.Contains("Wrapped:PremiereUtc must be", error.ToString());
    }

    // The container's time zone and culture have no say: no offset means UTC, and only ISO is read.
    [Theory]
    [InlineData("2026-12-20T18:00:00Z", "2026-12-20T18:00:00Z")]
    [InlineData("2026-12-20T19:00:00+01:00", "2026-12-20T18:00:00Z")]
    [InlineData("2026-12-20T18:00:00", "2026-12-20T18:00:00Z")]
    [InlineData("2026-12-20T18:00", "2026-12-20T18:00:00Z")]
    [InlineData(" 2026-12-20T18:00:00.5Z ", "2026-12-20T18:00:00.5Z")]
    [InlineData("2026-12-20", "2026-12-20T00:00:00Z")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void ThePremiere_IsReadAsAnIsoMoment_UtcUnlessItSaysOtherwise(string? configured, string? expected)
    {
        WrappedOptions options = new() { PremiereUtc = configured };

        Assert.True(options.TryReadPremiere(out var premiere));
        Assert.Equal(expected is null ? null : DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture), premiere);
        Assert.Equal(premiere, options.Premiere);
    }

    [Fact]
    public void APremiereThatIsNoMoment_OpensNothing()
    {
        WrappedOptions options = new() { PremiereUtc = "05/06/2026" };

        Assert.False(options.TryReadPremiere(out _));
        Assert.Null(options.Premiere);
    }

    [Fact]
    public async Task AnEmptyPremiere_IsNoPremiere()
    {
        await using var host = await StartAsync(rawPremiere: "");
        var member = await host.SignInAsync(MemberId, member: true);

        Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync("/api/wrapped", member));
    }

    [Theory]
    [InlineData(200UL, false, 200UL, true)]
    [InlineData(200UL, false, 201UL, false)]
    [InlineData(200UL, true, 201UL, true)]
    [InlineData(null, false, 200UL, false)]
    [InlineData(null, true, 200UL, true)]
    public void MayOpen_IsTheOwnerOrSomebodyWhoSeesEveryone(ulong? viewer, bool seesEveryone, ulong member, bool expected) =>
        Assert.Equal(expected, new WrappedViewer(viewer, seesEveryone).MayOpen(member));

    private static async Task<AccessHost> StartAsync(
        DateTimeOffset? premiere = null, bool? adminPreview = null, string? rawPremiere = null, FakeChecker? checker = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        Dictionary<string, string?> settings = new()
        {
            ["Auth:Mode"] = "Discord",
            ["Auth:GuildId"] = "1",
            ["Auth:AdminUserIds:0"] = AdminId.ToString(),
            ["Auth:OpsApiKey"] = OpsKey,
            ["Auth:Discord:ClientId"] = "client",
            ["Auth:Discord:ClientSecret"] = "secret",
        };
        if (rawPremiere is not null || premiere is not null)
            settings["Wrapped:PremiereUtc"] = rawPremiere ?? premiere!.Value.ToString("O");
        if (adminPreview is { } preview)
            settings["Wrapped:AdminPreview"] = preview ? "true" : "false";
        builder.Configuration.AddInMemoryCollection(settings);

        var time = new FakeTimeProvider(Now);
        var wrapped = new RecordingWrapped();
        // Before AddDashboardAuth, which only adds the system clock when there is none.
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddDashboardAuth(builder.Configuration, new TestHostEnvironment { EnvironmentName = "Production" });
        builder.Services.AddSingleton<IGuildMembershipChecker>(checker ?? new FakeChecker());
        builder.Services.AddSingleton<IWrappedService>(wrapped);
        builder.Services.AddControllers()
            .ConfigureApplicationPartManager(parts => parts.FeatureProviders.Add(new Only<WrappedController>()))
            .AddJsonOptions(o => DashboardJson.Configure(o.JsonSerializerOptions));

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapAuthEndpoints();
        app.MapControllers();
        app.MapPost("/test/sign-in", async (HttpContext ctx, ulong id, bool member, long checkedAt) =>
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, id.ToString()),
                new Claim(ClaimTypes.Name, $"user{id}"),
                new Claim(DashboardAuth.MemberClaim, member ? "true" : "false"),
                new Claim(DashboardAuth.MemberCheckedAtClaim, checkedAt.ToString()),
            ], "test");
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        }).AllowAnonymous();
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        // Secure cookies are never sent over http by a CookieContainer, so the test carries them by hand.
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(address),
        };
        return new AccessHost(app, client, time, wrapped);
    }

    // The app's assembly holds every controller of the dashboard; this host wants one of them.
    private sealed class Only<TController> : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(TController).GetTypeInfo());
        }
    }

    private sealed class RecordingWrapped : IWrappedService
    {
        private readonly ConcurrentQueue<string> _asked = new();

        public IReadOnlyList<string> Asked => [.. _asked];

        public Task<WrappedIndexDto?> GetIndexAsync(WrappedAccessDto access, CancellationToken cancellationToken) =>
            Task.FromResult<WrappedIndexDto?>(new WrappedIndexDto(new WrappedGuildDto(1, "Ziomki", null), [], "2026", DateTime.UnixEpoch, access));

        public Task<WrappedServerDto?> GetServerAsync(string period, CancellationToken cancellationToken)
        {
            _asked.Enqueue($"server:{period}");
            return Task.FromResult<WrappedServerDto?>(null);
        }

        public Task<WrappedPersonalDto?> GetPersonalAsync(string period, ulong userId, CancellationToken cancellationToken)
        {
            _asked.Enqueue($"personal:{period}:{userId}");
            return Task.FromResult<WrappedPersonalDto?>(null);
        }
    }

    private sealed class FakeChecker : IGuildMembershipChecker
    {
        public MembershipStatus Status { get; set; } = MembershipStatus.Member;
        public Task<MembershipStatus> CheckAsync(ulong userId, CancellationToken cancellationToken) => Task.FromResult(Status);
    }

    private sealed record AccessView(bool OpenToMembers, bool SeesEveryone, bool OwnerOnly);

    private sealed class AccessHost(WebApplication app, HttpClient client, FakeTimeProvider time, RecordingWrapped wrapped) : IAsyncDisposable
    {
        public FakeTimeProvider Time => time;
        public RecordingWrapped Wrapped => wrapped;

        public async Task<string> SignInAsync(ulong id, bool member, DateTimeOffset? checkedAt = null)
        {
            // The cookie's own clock is the real one: a fresh sign-in must not look stale to the recheck.
            var at = (checkedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            var response = await client.PostAsync($"/test/sign-in?id={id}&member={member}&checkedAt={at}", null);
            response.EnsureSuccessStatusCode();
            return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        }

        public async Task<HttpStatusCode> StatusAsync(string path, string? cookie = null, string? bearer = null)
        {
            using var response = await SendAsync(path, cookie, bearer);
            return response.StatusCode;
        }

        public async Task<string[]> FeaturesAsync(string cookie)
        {
            using var response = await SendAsync("/auth/me", cookie, null);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return [.. json.RootElement.GetProperty("features").EnumerateArray().Select(f => f.GetString()!)];
        }

        public async Task<AccessView> AccessAsync(string cookie)
        {
            using var response = await SendAsync("/api/wrapped", cookie, null);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var access = json.RootElement.GetProperty("access");
            return new AccessView(
                access.GetProperty("openToMembers").GetBoolean(),
                access.GetProperty("seesEveryone").GetBoolean(),
                access.GetProperty("ownerOnly").GetBoolean());
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.DisposeAsync();
        }

        private Task<HttpResponseMessage> SendAsync(string path, string? cookie, string? bearer)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (cookie is not null)
                request.Headers.Add("Cookie", cookie);
            if (bearer is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return client.SendAsync(request);
        }
    }
}
