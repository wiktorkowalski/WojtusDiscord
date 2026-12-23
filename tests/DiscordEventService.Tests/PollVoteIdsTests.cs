using DiscordEventService.Services.EventHandlers;
using DSharpPlus.Entities;
using DSharpPlus.Net.Serialization;
using Newtonsoft.Json.Linq;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class PollVoteIdsTests
{
    [Fact]
    public void ReadIds_ReturnsTheIdsOfThePayload()
    {
        var update = DiscordJson.ToDiscordObject<DiscordPollVoteUpdate>(JObject.Parse(
            """{"user_id":"1","channel_id":"22","message_id":"333","guild_id":"4","answer_id":5}"""));

        Assert.Equal((333UL, 22UL, 5), PollEventHandler.ReadIds(update));
    }
}
