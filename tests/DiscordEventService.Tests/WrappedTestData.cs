using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Services.Wrapped;

namespace DiscordEventService.Tests;

// A hand-built WrappedDataset for the calculator tests: what a test puts in and nothing else.
// The rules the loader applies (bots out, threads rolled up, reactions folded) are already
// applied by hand here; WrappedLoaderTests checks the loader itself against Postgres.
internal sealed class WrappedTestData
{
    // "Now" of every calculator test: 2025 is the last finished year, 2026 the one still running.
    public static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    private readonly Dictionary<ulong, WrappedUser> _users = [];
    private readonly Dictionary<ulong, WrappedChannel> _channels = [];
    private readonly List<WrappedMessage> _messages = [];
    private readonly Dictionary<ulong, ulong> _authors = [];
    private readonly List<WrappedReaction> _reactions = [];
    private readonly List<WrappedMention> _mentions = [];
    private readonly List<WrappedEdit> _edits = [];
    private readonly List<WrappedTyping> _typing = [];
    private readonly List<WrappedMeme> _memes = [];
    private readonly List<VoiceInterval> _voice = [];
    private readonly List<ActivitySession> _activities = [];
    private readonly List<WrappedDeviceTime> _devices = [];
    private readonly List<WrappedBotUsage> _botUsage = [];
    private readonly List<WrappedNameChange> _names = [];
    private readonly List<WrappedPollVote> _votes = [];
    private readonly List<TimeRange> _downtime = [];
    private ulong _nextMessageId = 1_000;
    private ulong _nextAttachmentId = 50_000;

    public static WrappedPeriod AllTime => WrappedPeriod.AllTime(Now);

    // Guild-local (Europe/Warsaw) wall clock as UTC, so a test reads like the slide it checks.
    public static DateTime Local(int year, int month, int day, int hour = 12, int minute = 0, int second = 0) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified), WrappedPeriod.Zone);

    public static WrappedPeriod Year(int year) => WrappedPeriod.ForYear(year, Now);

    public WrappedTestData User(ulong id, string name, bool isBot = false, DateTime? joinedAtUtc = null, string? nickname = null)
    {
        _users[id] = new WrappedUser(id, name, null, nickname, null, isBot, joinedAtUtc);
        return this;
    }

    // homeId: the parent of a thread, whose messages count for it.
    public WrappedTestData Channel(ulong id, string name, ChannelType type = ChannelType.Text, ulong? homeId = null, bool isNsfw = false)
    {
        _channels[id] = new WrappedChannel(id, name, type, homeId ?? id, isNsfw);
        return this;
    }

    public WrappedMessage Message(
        ulong authorId, ulong channelId, DateTime atUtc, string content,
        ulong? replyTo = null, bool deleted = false, bool toBot = false, bool attachments = false)
    {
        var message = new WrappedMessage
        {
            Id = _nextMessageId++,
            AuthorId = authorId,
            ChannelId = _channels.TryGetValue(channelId, out var channel) ? channel.HomeId : channelId,
            SourceChannelId = channelId,
            CreatedAtUtc = atUtc,
            Local = WrappedPeriod.ToLocal(atUtc),
            Content = content,
            ReplyToId = replyTo,
            HasAttachments = attachments,
            IsDeleted = deleted,
            ToBot = toBot,
            Text = deleted ? MessageText.Empty : WrappedText.Analyze(content),
        };
        _messages.Add(message);
        _authors[message.Id] = authorId;
        return message;
    }

    // count messages by one author, the first at fromUtc and the next ones every step.
    public List<WrappedMessage> Messages(ulong authorId, ulong channelId, DateTime fromUtc, int count, TimeSpan step, Func<int, string> content)
    {
        List<WrappedMessage> messages = new(count);
        for (var i = 0; i < count; i++)
            messages.Add(Message(authorId, channelId, fromUtc + (step * i), content(i)));
        return messages;
    }

    // A message of a bot: not in Messages, but its author is known (the target of a reply).
    public ulong BotMessage(ulong botId)
    {
        var id = _nextMessageId++;
        _authors[id] = botId;
        return id;
    }

    // addedAtUtc null = known from a backfill only.
    public WrappedTestData React(WrappedMessage message, ulong reactorId, string emote = "👍", ulong? emoteId = null, DateTime? addedAtUtc = null)
    {
        _reactions.Add(new WrappedReaction(message, reactorId, new WrappedEmote(emote, emoteId, false), addedAtUtc));
        return this;
    }

    public WrappedTestData Mention(WrappedMessage message, ulong mentionedUserId)
    {
        _mentions.Add(new WrappedMention(message, mentionedUserId));
        return this;
    }

    public WrappedTestData Edit(WrappedMessage message, DateTime atUtc)
    {
        _edits.Add(new WrappedEdit(message, atUtc));
        return this;
    }

    public WrappedTestData Typing(ulong userId, ulong channelId, DateTime atUtc)
    {
        _typing.Add(new WrappedTyping(userId, channelId, atUtc));
        return this;
    }

    public WrappedTestData Meme(WrappedMessage message, string? hash, string[]? templates = null, string[]? tags = null, string? franchise = null)
    {
        _memes.Add(new WrappedMeme(message, _nextAttachmentId++, hash, templates ?? [], tags ?? [], franchise, null, null));
        return this;
    }

    public WrappedTestData Voice(
        ulong userId, ulong channelId, DateTime startUtc, DateTime endUtc,
        bool muted = false, bool deafened = false, bool streaming = false, bool video = false)
    {
        _voice.Add(new VoiceInterval(userId, channelId, startUtc, endUtc, muted, deafened, streaming, video));
        return this;
    }

    // activeHours null = somebody at the keyboard the whole time.
    public WrappedTestData Activity(
        ulong userId, string name, DateTime startUtc, double hours, double? activeHours = null, int type = PresenceTimeline.Playing)
    {
        _activities.Add(new ActivitySession(
            userId, name, type, startUtc, startUtc.AddHours(hours), hours * 3600, (activeHours ?? hours) * 3600));
        return this;
    }

    public WrappedTestData Device(ulong userId, int year, double desktopHours, double mobileHours, double webHours, double onlineHours)
    {
        _devices.Add(new WrappedDeviceTime(userId, year, desktopHours * 3600, mobileHours * 3600, webHours * 3600, onlineHours * 3600));
        return this;
    }

    public WrappedTestData BotUsage(ulong userId, DateTime atUtc, Guid conversationId, int turn, double costUsd)
    {
        _botUsage.Add(new WrappedBotUsage(userId, atUtc, conversationId, turn, costUsd, 100));
        return this;
    }

    public WrappedTestData NameChange(ulong userId, DateTime atUtc, string? before, string? after)
    {
        _names.Add(new WrappedNameChange(userId, atUtc, before, after));
        return this;
    }

    public WrappedTestData PollVote(ulong userId, DateTime atUtc)
    {
        _votes.Add(new WrappedPollVote(userId, atUtc));
        return this;
    }

    public WrappedTestData Downtime(DateTime startUtc, DateTime endUtc)
    {
        _downtime.Add(new TimeRange(startUtc, endUtc));
        return this;
    }

    public WrappedDataset Build(DateTime? loadedAtUtc = null) => new()
    {
        LoadedAtUtc = loadedAtUtc ?? Now,
        GuildId = 9000,
        GuildName = "Testowo",
        GuildIconHash = null,
        Users = _users,
        Channels = _channels,
        Emotes = [],
        // A stable sort: messages of one instant stay in the order the test wrote them.
        Messages = [.. _messages.OrderBy(m => m.CreatedAtUtc)],
        MessageAuthors = _authors,
        Reactions = _reactions,
        Mentions = _mentions,
        Edits = _edits,
        Typing = _typing,
        Memes = _memes,
        Downtime = new DowntimeWindows(_downtime),
        Voice = _voice,
        Activities = _activities,
        DeviceTime = _devices,
        BotUsage = _botUsage,
        NameChanges = _names,
        PollVotes = _votes,
        VoiceTrackedFromUtc = _voice.Count == 0 ? null : _voice.Min(v => v.StartUtc),
        PresenceTrackedFromUtc = _activities.Count == 0 ? null : _activities.Min(a => a.StartUtc),
    };

    public WrappedCalculators For(WrappedPeriod period) => new(Build(), period);
}

// The calculators of one period, wired the way WrappedStory wires them. The tests call them
// directly: the story swallows a calculator that throws, and a test wants to see it.
internal sealed class WrappedCalculators
{
    public WrappedCalculators(WrappedDataset data, WrappedPeriod period)
    {
        Slice = new WrappedSlice(data, period);
        Messages = new WrappedMessageStats(Slice);
        Text = new WrappedTextStats(Slice);
        Voice = new WrappedVoiceStats(Slice);
        Social = new WrappedSocialStats(Slice, Voice, Text);
        Activity = new WrappedActivityStats(Slice);
        Extras = new WrappedExtrasStats(Slice, Social, Text);
        Awards = new WrappedAwards(Slice, Messages, Text, Social, Voice, Activity, Extras);
    }

    public WrappedSlice Slice { get; }
    public WrappedMessageStats Messages { get; }
    public WrappedTextStats Text { get; }
    public WrappedVoiceStats Voice { get; }
    public WrappedSocialStats Social { get; }
    public WrappedActivityStats Activity { get; }
    public WrappedExtrasStats Extras { get; }
    public WrappedAwards Awards { get; }
}
