using System.Xml.Linq;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace DiscordEventService.Infrastructure.Auth;

// Data Protection key ring in the data_protection_keys table. The default store is a folder in
// the container, so every deploy would make new keys and log everybody out of the dashboard.
internal sealed class DatabaseKeyRepository(IServiceScopeFactory scopes) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
        return [.. db.DataProtectionKeys.Select(k => k.Xml).AsEnumerable().Select(XElement.Parse)];
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
        db.DataProtectionKeys.Add(new DataProtectionKeyEntity
        {
            FriendlyName = friendlyName,
            Xml = element.ToString(SaveOptions.DisableFormatting),
        });
        db.SaveChanges();
    }
}
