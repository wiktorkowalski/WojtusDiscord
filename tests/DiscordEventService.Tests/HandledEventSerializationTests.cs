using System.Reflection;
using System.Runtime.CompilerServices;
using DiscordEventService.Services;
using DSharpPlus;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using Xunit;

namespace DiscordEventService.Tests;

// Guards raw_event_logs against a DSharpPlus bump: every EventArgs type a handler subscribes to is
// built with populated Discord entities and run through the real serializer. A new handler is picked
// up by reflection, so it is covered without editing this file.
public sealed class HandledEventSerializationTests
{
    private static readonly Type[] EventTypes = typeof(RawEventLogService).Assembly.GetTypes()
        .SelectMany(t => t.GetInterfaces())
        .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventHandler<>))
        .Select(i => i.GetGenericArguments()[0])
        .Distinct()
        // Its handlers answer button clicks outside EventPipeline, so it never reaches raw_event_logs.
        .Where(t => t != typeof(DSharpPlus.EventArgs.ComponentInteractionCreatedEventArgs))
        .OrderBy(t => t.Name)
        .ToArray();

    public static TheoryData<Type> HandledEventTypes() => new(EventTypes);

    [Fact]
    public void HandledEventTypes_FindsTheSubscribedEvents()
    {
        var names = EventTypes.Select(t => t.Name).ToList();

        Assert.True(names.Count >= 50, $"only {names.Count} handled event types found");
        Assert.Contains(nameof(DSharpPlus.EventArgs.MessageUpdatedEventArgs), names);
    }

    [Theory]
    [MemberData(nameof(HandledEventTypes))]
    public void SerializeEvent_PopulatedEventArgs_KeepsPayload(Type eventType)
    {
        var eventArgs = Populate(eventType);

        var result = NewService().SerializeEvent(eventArgs);

        Assert.False(result.Failed, $"{eventType.Name}: {result.Error}");
        Assert.NotEqual("{}", result.Json);
    }

    // Synthetic Discord payloads for the entities that carry converters or throwing navigation
    // getters (stickers, mentions, referenced message). Other entity types get a bare id.
    private static readonly Dictionary<Type, string> Fixtures = new()
    {
        [typeof(DiscordUser)] = """{"id":"5","username":"wojtus","discriminator":"0","global_name":"Wojtus"}""",
        [typeof(DiscordMember)] = """{"user":{"id":"5","username":"wojtus"},"nick":"w","roles":["11","12"],"joined_at":"2026-01-01T00:00:00+00:00"}""",
        [typeof(DiscordRole)] = """{"id":"11","name":"role","color":255,"permissions":"8","position":1}""",
        [typeof(DiscordEmoji)] = """{"id":"21","name":"wojak","animated":false}""",
        [typeof(DiscordChannel)] = """{"id":"7","guild_id":"1","name":"general","type":0,"flags":16,"permission_overwrites":[{"id":"11","type":0,"allow":"1024","deny":"0"}]}""",
        [typeof(DiscordThreadChannel)] = """{"id":"8","guild_id":"1","parent_id":"7","name":"thread","type":11,"thread_metadata":{"archived":false,"auto_archive_duration":60,"locked":false}}""",
        [typeof(DiscordForumChannel)] = """{"id":"9","guild_id":"1","name":"forum","type":15,"available_tags":[{"id":"51","name":"tag"}]}""",
        [typeof(DiscordGuild)] = """{"id":"1","name":"guild","owner_id":"5","roles":[{"id":"11","name":"role","permissions":"8"}],"emojis":[{"id":"21","name":"wojak"}]}""",
        [typeof(DiscordMessage)] = """
            {
              "id":"42","channel_id":"7","guild_id":"1","content":"hello <@5>","type":0,"flags":4,
              "timestamp":"2026-01-01T00:00:00+00:00","edited_timestamp":"2026-01-01T00:01:00+00:00",
              "author":{"id":"5","username":"wojtus"},
              "mentions":[{"id":"6","username":"other"}],"mention_roles":["11"],
              "attachments":[{"id":"31","filename":"a.png","size":12,"url":"https://cdn.example/a.png"}],
              "embeds":[{"title":"t","description":"d","fields":[{"name":"n","value":"v"}]}],
              "reactions":[{"count":1,"me":false,"emoji":{"id":null,"name":"x"}}],
              "sticker_items":[{"id":"1234","name":"wojak","format_type":1}],
              "stickers":[{"id":"1234","name":"wojak","guild_id":"999","type":2,"format_type":1}],
              "message_reference":{"message_id":"41","channel_id":"7","guild_id":"1"},
              "referenced_message":{"id":"41","channel_id":"7","content":"earlier","author":{"id":"6","username":"other"}}
            }
            """,
    };

    private static object Populate(Type type)
    {
        var instance = RuntimeHelpers.GetUninitializedObject(type);
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var property in current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                var value = Sample(property.PropertyType);
                if (value is null)
                    continue;
                if (property.GetSetMethod(nonPublic: true) is { } setter)
                    setter.Invoke(instance, [value]);
                else
                    current.GetField($"<{property.Name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?.SetValue(instance, value);
            }
        }
        return instance;
    }

    private static object? Sample(Type type)
    {
        if (type == typeof(string))
            return "sample";
        if (IsDiscordEntity(type))
            return Hydrate(type);
        if (type.IsGenericType && type.GetGenericArguments() is [var item] && IsDiscordEntity(item))
        {
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item))!;
            list.Add(Hydrate(item));
            return type.IsAssignableFrom(list.GetType()) ? list : null;
        }
        if (type.IsGenericType && type.GetGenericArguments() is [var key, var value] && key == typeof(ulong) && IsDiscordEntity(value))
        {
            var map = (System.Collections.IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(key, value))!;
            map.Add(1UL, Hydrate(value));
            return type.IsAssignableFrom(map.GetType()) ? map : null;
        }
        return null;
    }

    private static bool IsDiscordEntity(Type type)
        => type.IsClass && !type.IsAbstract && type.Namespace == typeof(DiscordUser).Namespace;

    private static object Hydrate(Type type)
    {
        var json = Fixtures.GetValueOrDefault(type, """{"id":"1"}""");
        return JsonConvert.DeserializeObject(json, type) ?? RuntimeHelpers.GetUninitializedObject(type);
    }

    // dbContext/logger are unused by SerializeEvent, so no DB needed here.
    private static RawEventLogService NewService()
        => new RawEventLogService(null!, NullLogger<RawEventLogService>.Instance);
}
