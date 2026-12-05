using System.Collections.Concurrent;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// One period of Wrapped: the calculators over its slice, and the two stories they add up to.
// Built once per period and dataset; the server story is computed on first use, a personal one
// when somebody opens it.
internal sealed class WrappedStory
{
    private readonly ILogger _logger;
    private readonly WrappedSlice _slice;
    private readonly WrappedMessageStats _messages;
    private readonly WrappedTextStats _text;
    private readonly WrappedVoiceStats _voice;
    private readonly WrappedSocialStats _social;
    private readonly WrappedActivityStats _activity;
    private readonly WrappedExtrasStats _extras;
    private readonly WrappedAwards _awards;
    private readonly Lazy<WrappedServerDto> _server;
    private readonly ConcurrentDictionary<ulong, Lazy<WrappedPersonalDto?>> _personal = new();

    public WrappedStory(WrappedDataset data, WrappedPeriod period, ILogger logger)
    {
        _logger = logger;
        _slice = new WrappedSlice(data, period);
        _messages = new WrappedMessageStats(_slice);
        _text = new WrappedTextStats(_slice);
        _voice = new WrappedVoiceStats(_slice);
        _social = new WrappedSocialStats(_slice, _voice, _text);
        _activity = new WrappedActivityStats(_slice);
        _extras = new WrappedExtrasStats(_slice, _social, _text);
        _awards = new WrappedAwards(_slice, _messages, _text, _social, _voice, _activity, _extras);
        _server = new(BuildServer);
    }

    public WrappedServerDto Server => _server.Value;

    // Null = nobody the story could be about: not a member the bot knows, a bot, a deleted
    // account, or somebody who never wrote, reacted or sat on voice here.
    public WrappedPersonalDto? Personal(ulong userId) =>
        _personal.GetOrAdd(userId, id => new Lazy<WrappedPersonalDto?>(() => BuildPersonal(id))).Value;

    private WrappedServerDto BuildServer()
    {
        var awards = List("awards", () => _awards.All);
        var titles = awards.ToDictionary(a => a.Member.Id, a => a.Title);
        var members = _social.Everyone
            .Select(id => new WrappedDirectoryEntryDto(
                _slice.Member(id), _slice.MessageCount(id), WrappedSlice.Hours(_slice.VoiceSeconds.GetValueOrDefault(id)), titles.GetValueOrDefault(id)))
            .OrderByDescending(m => m.Messages)
            .ThenByDescending(m => m.VoiceHours)
            .ThenBy(m => m.Member.Id)
            .ToList();

        return new WrappedServerDto(
            _slice.PeriodDto,
            _slice.Guild,
            members,
            _messages.ServerVolume(),
            Section("history", () => _messages.History(null)),
            Section("months", () => _messages.Months(null)),
            Section("rhythm", () => _messages.Rhythm(null)),
            Section("session", _social.Session),
            List("channels", () => _messages.Channels(null)),
            [.. _messages.Counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Take(10).Select(c => new WrappedPersonValueDto(_slice.Member(c.Key), c.Value))],
            Section("words", _text.ServerWords),
            Section("laughs", _text.Parliament),
            Section("reactions", _social.ServerReactions),
            Section("hit", () => _social.Hit(null)),
            List("duos", _social.Duos),
            Section("rally", _social.Rally),
            Section("monologue", _text.Monologue),
            Section("voice", _voice.ServerVoice),
            Section("games", _activity.ServerGames),
            Section("topListener", _activity.TopListener),
            Section("memes", _extras.ServerMemes),
            Section("milestones", () => _messages.Milestones(null)),
            List("records", _messages.ServerRecords),
            Section("cohorts", _messages.Cohorts),
            Section("bot", _extras.Bot),
            awards);
    }

    private WrappedPersonalDto? BuildPersonal(ulong userId)
    {
        var data = _slice.Data;
        if (!data.IsPresentable(userId)
            || (data.AllOf(userId).Count == 0 && !data.Voice.Any(v => v.UserId == userId) && !data.Reactions.Any(r => r.ReactorId == userId)))
            return null;

        return new WrappedPersonalDto(
            _slice.PeriodDto,
            _slice.Guild,
            _slice.Member(userId),
            Section("tenure", () => _messages.Tenure(userId))
                ?? new WrappedTenureDto(null, null, WrappedDatasetLoader.SnowflakeTime(userId), 0, 0, data.LastYear, [], null),
            Section("volume", () => _messages.Volume(userId)),
            Section("history", () => _messages.History(userId)),
            Section("months", () => _messages.Months(userId)),
            Section("rhythm", () => _messages.Rhythm(userId)),
            Section("streak", () => _messages.Streak(userId)),
            List("channels", () => _messages.Channels(userId)),
            Section("words", () => _text.Words(userId)),
            Section("laugh", () => _text.Laugh(userId)),
            Section("diacritics", () => _text.Diacritics(userId)),
            Section("swears", () => _text.Swears(userId)),
            Section("style", () => _text.Style(userId)),
            Section("mostYou", () => _text.MostYou(userId)),
            Section("reactions", () => _social.Reactions(userId)),
            Section("emoteQuiz", () => _social.EmoteQuiz(userId)),
            Section("hit", () => _social.Hit(userId)),
            Section("people", () => _social.People(userId)),
            Section("conversations", () => _social.Conversations(userId)),
            Section("voice", () => _voice.Voice(userId)),
            Section("games", () => _activity.Games(userId)),
            Section("listening", () => _activity.Listening(userId)),
            Section("devices", () => _activity.Devices(userId)),
            Section("memes", () => _extras.Memes(userId)),
            Section("quirks", () => _extras.Quirks(userId))
                ?? new WrappedQuirksDto(0, 0, 0, null, 0, 0, 0, [], 0, 0, null, 0, null, 0, 0, 0, null, 0),
            Section("milestones", () => _messages.Milestones(userId)),
            List("records", () => _messages.PersonalRecords(userId)),
            Section("award", () => _awards.Of(userId)));
    }

    // One slide's numbers must not cost the whole story: a section that throws is logged and
    // skipped, exactly like a section with too little data behind it.
    private T? Section<T>(string name, Func<T?> compute)
        where T : class
    {
        try
        {
            return compute();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wrapped section {Section} of period {Period} failed", name, _slice.Period.Key);
            return null;
        }
    }

    private IReadOnlyList<T> List<T>(string name, Func<IReadOnlyList<T>> compute) => Section(name, compute) ?? [];
}
