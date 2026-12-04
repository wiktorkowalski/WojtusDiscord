using DiscordEventService.Data;
using DiscordEventService.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiscordEventService.Tests;

// The login cookie must survive a deploy: a new container (a second provider here) reads the key
// ring the first one wrote to the database.
public sealed class DataProtectionKeyStoreTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task SecondProvider_UnprotectsWhatTheFirstProtected()
    {
        await using var first = BuildProvider();
        var payload = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("cookie").Protect("user-42");

        await using var second = BuildProvider();
        Assert.Equal("user-42", second.GetRequiredService<IDataProtectionProvider>().CreateProtector("cookie").Unprotect(payload));

        await using var scope = second.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DiscordDbContext>().DataProtectionKeys.CountAsync());
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<DiscordDbContext>(o => o.UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention());
        // The fixed name stands in for the content root path, which is the same in every container
        // but not in two test providers.
        services.AddDataProtection().SetApplicationName("test");
        services.AddOptions<KeyManagementOptions>()
            .Configure<IServiceScopeFactory>((options, scopes) => options.XmlRepository = new DatabaseKeyRepository(scopes));
        return services.BuildServiceProvider();
    }
}
