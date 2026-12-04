namespace DiscordEventService.Data.Entities.Core;

// One key of the ASP.NET Data Protection key ring, which signs the dashboard login cookie (#339).
// A secret: the assistant's query role has no SELECT here and SchemaCatalog hides the table.
public sealed class DataProtectionKeyEntity
{
    public int Id { get; set; }

    public string FriendlyName { get; set; } = "";

    // The key as Data Protection serialises it.
    public string Xml { get; set; } = "";
}
