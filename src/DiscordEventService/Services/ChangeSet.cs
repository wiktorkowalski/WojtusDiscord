using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiscordEventService.Infrastructure;
using DSharpPlus.Entities;

namespace DiscordEventService.Services;

// The changes_json of a channel, role or guild update: {"Bitrate":{"Before":64000,"After":96000}}. It holds the
// settings that have no column of their own.
internal sealed class ChangeSet
{
    // Discord ids are text, as in Discord's own JSON: a JavaScript number cannot hold them.
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new SnowflakeJsonConverter() } };

    private readonly JsonObject _changes = [];

    public ChangeSet Add<T>(string name, T before, T after)
    {
        var (old, current) = (JsonSerializer.SerializeToNode(before, JsonOptions), JsonSerializer.SerializeToNode(after, JsonOptions));
        if (!JsonNode.DeepEquals(old, current))
            _changes[name] = new JsonObject { ["Before"] = old, ["After"] = current };

        return this;
    }

    public string? ToJson() => _changes.Count > 0 ? _changes.ToJsonString() : null;

    public static ChangeSet OfChannel(DiscordChannel before, DiscordChannel after)
    {
        var changes = new ChangeSet()
            .Add("Type", (int)before.Type, (int)after.Type)
            .Add("ParentId", before.ParentId, after.ParentId)
            .Add("IsNsfw", before.IsNSFW, after.IsNSFW)
            .Add("RateLimitPerUser", before.PerUserRateLimit, after.PerUserRateLimit)
            .Add("Bitrate", before.Bitrate, after.Bitrate)
            .Add("UserLimit", before.UserLimit, after.UserLimit)
            .Add("VoiceRegion", RegionId(before), RegionId(after))
            .Add("VideoQualityMode", (int?)before.QualityMode, (int?)after.QualityMode)
            .Add("PermissionOverwrites", Overwrites(before), Overwrites(after));

        if (before is DiscordForumChannel forumBefore && after is DiscordForumChannel forumAfter)
        {
            // DiscordForumChannel hides DiscordChannel.Topic, so the topic columns of the event never see it.
            changes
                .Add("Topic", forumBefore.Topic, forumAfter.Topic)
                .Add("DefaultReaction", Reaction(forumBefore), Reaction(forumAfter))
                .Add("Tags", Tags(forumBefore), Tags(forumAfter))
                .Add("DefaultLayout", (int?)forumBefore.DefaultLayout, (int?)forumAfter.DefaultLayout)
                .Add("DefaultSortOrder", (int?)forumBefore.DefaultSortOrder, (int?)forumAfter.DefaultSortOrder)
                .Add("DefaultRateLimitPerUser", forumBefore.DefaultPerUserRateLimit, forumAfter.DefaultPerUserRateLimit);
        }

        return changes;
    }

    public static ChangeSet OfRole(DiscordRole before, DiscordRole after) => new ChangeSet()
        .Add("IsHoisted", before.IsHoisted, after.IsHoisted)
        .Add("IsMentionable", before.IsMentionable, after.IsMentionable)
        .Add("Position", before.Position, after.Position)
        .Add("IconHash", before.IconHash, after.IconHash)
        .Add("Emoji", before.Emoji?.Name, after.Emoji?.Name)
        .Add("SecondaryColor", before.Colors.SecondaryColor.Value, after.Colors.SecondaryColor.Value)
        .Add("TertiaryColor", before.Colors.TertiaryColor.Value, after.Colors.TertiaryColor.Value);

    // Only what DSharpPlus copies into GuildBefore. A change of the banner, the description or the invite address
    // is in audit_log_events.
    public static ChangeSet OfGuild(DiscordGuild before, DiscordGuild after) => new ChangeSet()
        .Add("AfkChannelId", before.AfkChannelId, after.AfkChannelId)
        .Add("AfkTimeout", before.AfkTimeout, after.AfkTimeout)
        .Add("DefaultMessageNotifications", (int)before.DefaultMessageNotifications, (int)after.DefaultMessageNotifications)
        .Add("ExplicitContentFilter", (int)before.ExplicitContentFilter, (int)after.ExplicitContentFilter)
        .Add("VerificationLevel", (int)before.VerificationLevel, (int)after.VerificationLevel)
        .Add("MfaLevel", (int)before.MfaLevel, (int)after.MfaLevel)
        .Add("Features", before.Features?.Order(), after.Features?.Order())
        .Add("SplashHash", before.SplashHash, after.SplashHash)
        .Add("DiscoverySplashHash", before.DiscoverySplashHash, after.DiscoverySplashHash)
        .Add("PreferredLocale", before.PreferredLocale, after.PreferredLocale)
        .Add("SystemChannelId", before.SystemChannelId, after.SystemChannelId)
        .Add("SystemChannelFlags", (int)before.SystemChannelFlags, (int)after.SystemChannelFlags)
        .Add("RulesChannelId", before.RulesChannelId, after.RulesChannelId)
        .Add("PublicUpdatesChannelId", before.PublicUpdatesChannelId, after.PublicUpdatesChannelId)
        .Add("WidgetEnabled", before.WidgetEnabled, after.WidgetEnabled)
        .Add("WidgetChannelId", before.WidgetChannelId, after.WidgetChannelId)
        .Add("PremiumProgressBarEnabled", before.PremiumProgressBarEnabled, after.PremiumProgressBarEnabled);

    private static IEnumerable<object> Overwrites(DiscordChannel channel) => channel.PermissionOverwrites
        .OrderBy(o => o.Id)
        .Select(o => new { o.Id, Type = (int)o.Type, Allow = o.Allowed.ToString(), Deny = o.Denied.ToString() });

    private static object? Reaction(DiscordForumChannel channel) => channel.DefaultReaction is { } reaction
        ? new { reaction.EmojiId, reaction.EmojiName }
        : null;

    // The public RtcRegion looks the id up in a list and throws for a region that is not in it.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_RtcRegionId")]
    private static extern string? RegionId(DiscordChannel channel);

    private static IEnumerable<object> Tags(DiscordForumChannel channel) => channel.AvailableTags
        .Select(t => new { t.Id, t.Name, t.Moderated });
}
