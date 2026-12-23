using DiscordEventService.Services;
using DSharpPlus;
using DSharpPlus.EventArgs;
using Xunit;

namespace DiscordEventService.Tests;

// An event that DSharpPlus knows and no handler takes is dropped without a log line. That is how the voice
// channel status was lost from 2026-10-21: a bump gave it a type, and the "Unknown event" line stopped.
public sealed class UnhandledEventTests
{
    [Fact]
    public void EveryDSharpPlusEvent_HasAHandlerOrIsLeftOutOnPurpose()
    {
        var handled = typeof(RawEventLogService).Assembly.GetTypes()
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventHandler<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        var unhandled = typeof(DiscordEventArgs).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && t.IsSubclassOf(typeof(DiscordEventArgs)))
            // Obsolete = DSharpPlus no longer sends it.
            .Where(t => !handled.Contains(t) && !t.IsDefined(typeof(ObsoleteAttribute), inherit: false))
            .Select(t => t.Name)
            .Order();

        Assert.Equal(LeftOut.Order(), unhandled);
    }

    private static readonly string[] LeftOut =
    [
        // DSharpPlus logs "Unknown event" for it, and gateway_frames keeps its text.
        nameof(UnknownEventArgs),

        // About the bot's own account, session or client, not about the guild.
        nameof(ClientErrorEventArgs),
        nameof(ClientStartedEventArgs),
        nameof(ClientStoppedEventArgs),
        nameof(RatelimitedEventArgs),
        nameof(SessionCreatedEventArgs),
        nameof(SocketErrorEventArgs),
        nameof(SocketEventArgs),
        nameof(SocketOpenedEventArgs),
        nameof(ThreadMemberUpdatedEventArgs),
        nameof(UserSettingsUpdatedEventArgs),
        nameof(UserSpeakingEventArgs),
        nameof(UserUpdatedEventArgs),
        nameof(ZombiedEventArgs),

        // The bot's own commands, and purchases it does not sell.
        nameof(ApplicationAuthorizedEventArgs),
        nameof(ApplicationCommandEventArgs),
        nameof(ApplicationCommandPermissionsUpdatedEventArgs),
        nameof(ContextMenuInteractionCreatedEventArgs),
        nameof(EntitlementCreatedEventArgs),
        nameof(EntitlementDeletedEventArgs),
        nameof(EntitlementUpdatedEventArgs),
        nameof(InteractionCreatedEventArgs),
        nameof(ModalSubmittedEventArgs),

        // Private channels are not stored.
        nameof(DmChannelDeletedEventArgs),

        // Carry no data of their own: the answer to a request the bot never sends, a bare "something changed",
        // a Discord outage, and a poll end that also comes as a message.
        nameof(ChannelInfoEventArgs),
        nameof(GuildIntegrationsUpdatedEventArgs),
        nameof(GuildUnavailableEventArgs),
        nameof(MessagePollCompletedEventArgs),
    ];
}
