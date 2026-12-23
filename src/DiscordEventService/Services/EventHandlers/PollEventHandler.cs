using System.Runtime.CompilerServices;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class PollEventHandler(EventPipeline pipeline) :
    IEventHandler<MessagePollVotedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, MessagePollVotedEventArgs e)
    {
        var update = e.PollVoteUpdate;
        if (update.Guild is null) return;

        var (messageId, channelId, answerId) = ReadIds(update);

        await pipeline.ExecuteAsync(e, "MessagePollVoted", nameof(PollEventHandler),
            update.Guild.Id, channelId, update.User?.Id, async ctx =>
            {
                ctx.Db.PollEvents.Add(new PollEventEntity
                {
                    MessageDiscordId = messageId,
                    ChannelDiscordId = channelId,
                    GuildDiscordId = update.Guild.Id,
                    UserDiscordId = update.User?.Id ?? 0,
                    AnswerId = answerId,
                    EventType = update.WasAdded ? PollEventType.VoteAdded : PollEventType.VoteRemoved,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    // DSharpPlus keeps the ids of the payload internal. Its public Message is only a cache lookup, null
    // for a poll older than the cache, and the answer has no public property at all.
    internal static (ulong MessageId, ulong ChannelId, int AnswerId) ReadIds(DiscordPollVoteUpdate update) =>
        (GetMessageId(update), GetChannelId(update), GetAnswerId(update));

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_MessageId")]
    private static extern ulong GetMessageId(DiscordPollVoteUpdate update);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_ChannelId")]
    private static extern ulong GetChannelId(DiscordPollVoteUpdate update);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_AnswerId")]
    private static extern int GetAnswerId(DiscordPollVoteUpdate update);
}
