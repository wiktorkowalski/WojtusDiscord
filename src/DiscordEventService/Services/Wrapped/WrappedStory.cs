using System.Collections.Concurrent;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// One period of Wrapped: the calculators over its slice, and the two stories they add up to.
// Built once per period and dataset; the server story is computed on first use, a personal one
// when somebody opens it.
internal sealed class WrappedStory
{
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

    public WrappedStory(WrappedDataset data, WrappedPeriod period)
    {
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

    // Null = nobody the story could be about: not a member the bot knows, a bot, or somebody
    // who never wrote, reacted or sat on voice here.
    public WrappedPersonalDto? Personal(ulong userId) =>
        _personal.GetOrAdd(userId, id => new Lazy<WrappedPersonalDto?>(() => BuildPersonal(id))).Value;

    private WrappedServerDto BuildServer()
    {
        var awards = _awards.All;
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
            _messages.History(null),
            _messages.Months(null),
            _messages.Rhythm(null),
            _social.Session(),
            _messages.Channels(null),
            [.. _messages.Counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Take(10).Select(c => new WrappedPersonValueDto(_slice.Member(c.Key), c.Value))],
            _text.ServerWords(),
            _text.Parliament(),
            _social.ServerReactions(),
            _social.Hit(null),
            _social.Duos(),
            _social.Rally(),
            _text.Monologue(),
            _voice.ServerVoice(),
            _activity.ServerGames(),
            _activity.TopListener(),
            _extras.ServerMemes(),
            _messages.Milestones(null),
            _messages.ServerRecords(),
            _messages.Cohorts(),
            _extras.Bot(),
            awards);
    }

    private WrappedPersonalDto? BuildPersonal(ulong userId)
    {
        var data = _slice.Data;
        if (data.Human(userId) is null
            || (data.AllOf(userId).Count == 0 && !data.Voice.Any(v => v.UserId == userId) && !data.Reactions.Any(r => r.ReactorId == userId)))
            return null;

        return new WrappedPersonalDto(
            _slice.PeriodDto,
            _slice.Guild,
            _slice.Member(userId),
            _messages.Tenure(userId),
            _messages.Volume(userId),
            _messages.History(userId),
            _messages.Months(userId),
            _messages.Rhythm(userId),
            _messages.Streak(userId),
            _messages.Channels(userId),
            _text.Words(userId),
            _text.Laugh(userId),
            _text.Diacritics(userId),
            _text.Swears(userId),
            _text.Style(userId),
            _text.MostYou(userId),
            _social.Reactions(userId),
            _social.EmoteQuiz(userId),
            _social.Hit(userId),
            _social.People(userId),
            _social.Conversations(userId),
            _voice.Voice(userId),
            _activity.Games(userId),
            _activity.Listening(userId),
            _activity.Devices(userId),
            _extras.Memes(userId),
            _extras.Quirks(userId),
            _messages.Milestones(userId),
            _messages.PersonalRecords(userId),
            _awards.Of(userId));
    }
}
