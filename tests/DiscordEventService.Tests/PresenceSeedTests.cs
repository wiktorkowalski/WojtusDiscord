using System.Reflection;
using DiscordEventService.Services;
using DSharpPlus;
using DSharpPlus.Entities;
using Newtonsoft.Json;
using Xunit;

namespace DiscordEventService.Tests;

// Sends GUILD_CREATE through the real DSharpPlus dispatch: what stays in its cache after a new session
// is the reason for the rule in PresenceStatusTracker.Seed.
public sealed class PresenceSeedTests
{
    private const ulong GuildId = 1;
    private const ulong Stays = 11;
    private const ulong Leaves = 12;

    private static readonly MethodInfo Dispatch = typeof(DiscordClient)
        .GetMethod("HandleDispatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly DiscordClient _client = DiscordClientBuilder.CreateDefault("MTIz.dummy.token", DiscordIntents.All).Build();
    private readonly PresenceStatusTracker _statuses = new();

    [Fact]
    public async Task Seed_AfterANewSession_ReadsAMissingMemberAsOffline()
    {
        await SendGuildCreateAsync(Stays, Leaves);
        _statuses.Seed(_client.Guilds[GuildId]);
        Assert.Equal(DiscordUserStatus.Online, PresenceOf(Leaves).Status);

        await SendGuildCreateAsync(Stays);
        _statuses.Seed(_client.Guilds[GuildId]);

        Assert.True(PresenceStatusTracker.IsOffline(PresenceOf(Leaves)));
        Assert.Equal(default, _statuses.Observe(Leaves, PresenceOf(Leaves)).After);
        Assert.False(PresenceStatusTracker.IsOffline(PresenceOf(Stays)));
        Assert.Equal(new DeviceStatuses(1, 0, 0), _statuses.Observe(Stays, PresenceOf(Stays)).After);
    }

    private DiscordPresence PresenceOf(ulong userId) => _client.Guilds[GuildId].Members[userId].Presence!;

    private Task SendGuildCreateAsync(params ulong[] online)
    {
        var presences = online.Select(id =>
            $$$"""{"user":{"id":"{{{id}}}"},"status":"online","client_status":{"desktop":"online"},"activities":[]}""");
        var members = new[] { Stays, Leaves }.Select(id =>
            $$$"""{"user":{"id":"{{{id}}}","username":"u{{{id}}}","discriminator":"0"},"roles":[],"joined_at":"2026-01-01T00:00:00Z"}""");
        var json = $$"""
            {"op":0,"s":1,"t":"GUILD_CREATE","d":{"id":"{{GuildId}}","name":"g","owner_id":"{{Stays}}","member_count":2,
             "channels":[],"roles":[],"emojis":[],"members":[{{string.Join(',', members)}}],"presences":[{{string.Join(',', presences)}}]}
            }
            """;
        var payload = JsonConvert.DeserializeObject(json, Dispatch.GetParameters()[0].ParameterType);
        return (Task)Dispatch.Invoke(_client, [payload])!;
    }
}
