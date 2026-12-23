using System.Globalization;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// Who talks, reacts and sits with whom: conversations, rallies, reactions and the "orbit".
internal sealed class WrappedSocialStats
{
    private static readonly TimeSpan ConversationGap = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Nearby = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan BurstGap = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromHours(1);

    // A reaction later than this was not a reflex: somebody scrolled back.
    private static readonly TimeSpan LiveReaction = TimeSpan.FromHours(6);

    private readonly WrappedSlice _slice;
    private readonly WrappedDataset _data;
    private readonly WrappedVoiceStats _voice;
    private readonly WrappedTextStats _text;
    private readonly Lazy<List<List<WrappedMessage>>> _channels;
    private readonly Lazy<List<Conversation>> _conversations;
    private readonly Lazy<List<RallyRun>> _rallies;
    private readonly Lazy<List<Response>> _responses;
    private readonly Lazy<Links> _links;
    private readonly Lazy<HashSet<ulong>> _people;
    private readonly Lazy<Dictionary<ulong, List<Bond>>> _orbits;
    private readonly Lazy<ReactionFacts> _facts;

    public WrappedSocialStats(WrappedSlice slice, WrappedVoiceStats voice, WrappedTextStats text)
    {
        _slice = slice;
        _data = slice.Data;
        _voice = voice;
        _text = text;
        _channels = new(() => [.. slice.Chat.GroupBy(m => m.SourceChannelId).Select(g => g.ToList())]);
        _conversations = new(BuildConversations);
        _rallies = new(BuildRallies);
        _responses = new(BuildResponses);
        _links = new(BuildLinks);
        _people = new(() => [.. slice.ByAuthor.Keys
            .Concat(slice.Reactions.Select(r => r.ReactorId))
            .Concat(voice.Ranked.Keys)
            .Where(slice.Data.IsPresentable)]);
        _orbits = new(BuildOrbits);
        _facts = new(BuildFacts);
    }

    // Everybody who wrote, reacted or sat on voice in the period and whose account still exists:
    // the people an orbit, a duo or an award can name.
    public IReadOnlyCollection<ulong> Everyone => _people.Value;

    // ---- Conversations ----

    public WrappedConversationsDto? Conversations(ulong userId)
    {
        var shared = _conversations.Value.Where(c => c.Authors.Count >= 2).ToList();
        var started = shared.Where(c => c.Starter == userId).ToList();
        var joined = shared.Count(c => c.Starter != userId && c.Authors.Contains(userId));
        if (started.Count + joined < 5)
            return null;

        // Who shows up when this member starts talking, more than they show up anyway.
        WrappedMemberDto? summoned = null;
        double summonedRate = 0, summonedLift = 1.15;
        foreach (var other in started.SelectMany(c => c.Authors).Where(a => a != userId && _data.IsPresentable(a)).GroupBy(a => a).Where(g => g.Count() >= 3))
        {
            var elsewhere = shared.Where(c => c.Starter != other.Key && c.Starter != userId).ToList();
            var usual = (elsewhere.Count(c => c.Authors.Contains(other.Key)) + 1.0) / (elsewhere.Count + 2.0);
            var rate = other.Count() / (double)started.Count;
            // Joining one conversation in five is the least that counts as "shows up".
            if (rate >= 0.2 && rate / usual > summonedLift)
                (summoned, summonedRate, summonedLift) = (_slice.Member(other.Key), WrappedSlice.Share(other.Count(), started.Count), rate / usual);
        }

        var replies = _responses.Value.Where(r => r.Responder == userId).Select(r => r.Seconds).ToList();
        var fastest = _responses.Value.Where(r => r.To == userId && _data.IsPresentable(r.Responder))
            .GroupBy(r => r.Responder)
            .Where(g => g.Count() >= 5)
            .Select(g => (g.Key, Median: WrappedSlice.Median([.. g.Select(r => r.Seconds)])))
            .OrderBy(g => g.Median).ThenBy(g => g.Key)
            .FirstOrDefault();

        return new WrappedConversationsDto(
            started.Count,
            joined,
            summoned,
            summonedRate,
            shared.Count(c => c.Messages >= 4 && c.Last == userId),
            RallyDto(_rallies.Value.Where(r => r.First == userId || r.Second == userId)),
            replies.Count >= 15 ? Math.Round(WrappedSlice.Median(replies), 1) : null,
            fastest.Key == 0 ? null : new WrappedPersonValueDto(_slice.Member(fastest.Key), Math.Round(fastest.Median, 1)));
    }

    // Conversations a member started that somebody joined, and the ones they had the last word in.
    public (int Started, int LastWords, int Joined) ConversationProfile(ulong userId)
    {
        var shared = _conversations.Value.Where(c => c.Authors.Count >= 2).ToList();
        return (
            shared.Count(c => c.Starter == userId),
            shared.Count(c => c.Messages >= 4 && c.Last == userId),
            shared.Count(c => c.Starter != userId && c.Authors.Contains(userId)));
    }

    public WrappedRallyDto? Rally() => RallyDto(_rallies.Value);

    private WrappedRallyDto? RallyDto(IEnumerable<RallyRun> rallies)
    {
        var best = rallies.OrderByDescending(r => r.Turns).ThenBy(r => r.StartUtc).FirstOrDefault();
        return best is null
            ? null
            : new WrappedRallyDto(
                _slice.Member(best.First), _slice.Member(best.Second), best.Turns,
                Math.Round((best.EndUtc - best.StartUtc).TotalMinutes, 1), _slice.ChannelName(best.ChannelId), WrappedSlice.LocalStamp(best.StartUtc));
    }

    // The biggest sitting of the whole server: everybody writing with no half-hour of silence.
    // Scored so that many people beat one person with many messages.
    public WrappedSessionDto? Session()
    {
        var messages = _slice.Chat;
        (int From, int To, double Score) best = default;
        var start = 0;
        for (var i = 1; i <= messages.Count; i++)
        {
            if (i < messages.Count && messages[i].CreatedAtUtc - messages[i - 1].CreatedAtUtc <= ConversationGap)
                continue;

            if (i - start >= 40)
            {
                var authors = new Dictionary<ulong, int>();
                for (var j = start; j < i; j++)
                    authors[messages[j].AuthorId] = authors.GetValueOrDefault(messages[j].AuthorId) + 1;

                var score = Math.Pow(authors.Values.Sum(c => Math.Sqrt(c)), 2);
                if (authors.Count >= 3 && score > best.Score)
                    best = (start, i, score);
            }

            start = i;
        }

        if (best.Score <= 0)
            return null;

        var session = messages.Skip(best.From).Take(best.To - best.From).ToList();
        var from = session[0].CreatedAtUtc;
        var series = new int[(int)((session[^1].CreatedAtUtc - from).TotalMinutes / 5) + 1];
        foreach (var message in session)
            series[(int)((message.CreatedAtUtc - from).TotalMinutes / 5)]++;

        var channel = session.GroupBy(m => m.ChannelId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        return new WrappedSessionDto(
            from,
            session[^1].CreatedAtUtc,
            session.Count,
            session.Select(m => m.AuthorId).Distinct().Count(),
            _slice.Top(session.GroupBy(m => m.AuthorId).Select(g => KeyValuePair.Create(g.Key, (double)g.Count())), 8),
            _slice.ChannelName(channel),
            _text.Distinctive(session, 5),
            series,
            Hit(session));
    }

    // ---- Reactions ----

    public WrappedReactionsDto? Reactions(ulong userId)
    {
        var given = _slice.ReactionsByReactor[userId].Where(r => !r.IsSelf).ToList();
        var received = _slice.ReactionsByAuthor[userId].Where(r => !r.IsSelf).ToList();
        if (given.Count + received.Count < 10)
            return null;

        var facts = _facts.Value;
        var fan = received.Where(r => _data.IsPresentable(r.ReactorId))
            .GroupBy(r => r.ReactorId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
        var idol = given.Where(r => _data.IsPresentable(r.Message.AuthorId))
            .GroupBy(r => r.Message.AuthorId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
        var latency = facts.Latency.GetValueOrDefault(userId);
        return new WrappedReactionsDto(
            given.Count,
            received.Count,
            given.Select(r => r.Emote.Key).Distinct().Count(),
            TopEmotes(given, 5),
            TopEmotes(received, 5),
            fan is not null && fan.Count() >= 5 ? new WrappedPersonValueDto(_slice.Member(fan.Key), fan.Count()) : null,
            idol is not null && idol.Count() >= 5 ? new WrappedPersonValueDto(_slice.Member(idol.Key), idol.Count()) : null,
            WrappedSlice.Share(facts.Laughed.GetValueOrDefault(userId), _slice.MessageCount(userId)),
            facts.Laughed.GetValueOrDefault(userId) == 0 ? 0 : _slice.Rank(facts.Funny, userId),
            _slice.ReactionsByReactor[userId].Count(r => r.IsSelf),
            latency is { Count: >= 15 } ? Math.Round(WrappedSlice.Median(latency), 1) : null,
            facts.First.GetValueOrDefault(userId));
    }

    // "Guess your number one emote": only when the answer is clear and there are three decoys.
    public WrappedEmoteQuizDto? EmoteQuiz(ulong userId)
    {
        var top = _slice.ReactionsByReactor[userId].Where(r => !r.IsSelf)
            .GroupBy(r => r.Emote.Key)
            .Select(g => (Emote: g.First().Emote, Count: g.Count()))
            .OrderByDescending(e => e.Count).ThenBy(e => e.Emote.Key, StringComparer.Ordinal)
            .Take(4)
            .ToList();
        if (top.Count < 4 || top[0].Count < 5 || top[0].Count == top[1].Count)
            return null;

        var seed = userId.ToString(CultureInfo.InvariantCulture);
        var options = top.OrderBy(e => WrappedSlice.Hash(seed + e.Emote.Key)).ThenBy(e => e.Emote.Key, StringComparer.Ordinal).ToList();
        return new WrappedEmoteQuizDto(
            [.. options.Select(e => WrappedSlice.Emote(e.Emote))],
            options.FindIndex(e => e.Emote.Key == top[0].Emote.Key),
            top[0].Count);
    }

    public WrappedServerReactionsDto? ServerReactions()
    {
        var reactions = _slice.Reactions.Where(r => !r.IsSelf).ToList();
        if (reactions.Count < 20)
            return null;

        var facts = _facts.Value;
        var funniest = facts.Funny.Where(f => _data.IsPresentable(f.Key)).OrderByDescending(f => f.Value).ThenBy(f => f.Key).FirstOrDefault();
        var fastest = facts.Latency.Where(l => l.Value.Count >= 15 && _data.IsPresentable(l.Key))
            .Select(l => (l.Key, Median: WrappedSlice.Median(l.Value)))
            .OrderBy(l => l.Median).ThenBy(l => l.Key)
            .FirstOrDefault();
        return new WrappedServerReactionsDto(
            reactions.Count,
            reactions.Select(r => r.Emote.Key).Distinct().Count(),
            TopEmotes(reactions, 8),
            _slice.Top(reactions.GroupBy(r => r.ReactorId).Select(g => KeyValuePair.Create(g.Key, (double)g.Count())), 5),
            _slice.Top(reactions.GroupBy(r => r.Message.AuthorId).Select(g => KeyValuePair.Create(g.Key, (double)g.Count())), 5),
            funniest.Value > 0
                ? new WrappedPersonValueDto(_slice.Member(funniest.Key), WrappedSlice.Share(facts.Laughed.GetValueOrDefault(funniest.Key), _slice.MessageCount(funniest.Key)))
                : null,
            fastest.Key == 0 ? null : new WrappedPersonValueDto(_slice.Member(fastest.Key), Math.Round(fastest.Median, 1)));
    }

    // The message with the most people reacting: of one member, or of everybody.
    public WrappedQuoteDto? Hit(ulong? userId) => Hit(userId is { } id ? _slice.Of(id) : _slice.Messages);

    private WrappedQuoteDto? Hit(IReadOnlyList<WrappedMessage> messages)
    {
        WrappedMessage? best = null;
        (int Reactors, int Reactions) bestScore = (2, 0);
        foreach (var message in messages)
        {
            var reactions = _slice.ReactionsByMessage[message.Id];
            if (!reactions.Any() || !_slice.Quotable(message))
                continue;

            // A ping of the whole server or of a role collects reactions for being a ping, and
            // often as votes ("thumbs up who plays tonight"). And a slide has to have something to
            // show: words, or an indexed image.
            if (message.Content.Contains("@everyone", StringComparison.Ordinal) || message.Content.Contains("@here", StringComparison.Ordinal)
                || message.Content.Contains("<@&", StringComparison.Ordinal)
                || (message.Text.Plain.Length == 0 && !_data.MemeByMessageId.ContainsKey(message.Id)))
                continue;

            var score = (reactions.Where(r => !r.IsSelf).Select(r => r.ReactorId).Distinct().Count(), reactions.Count());
            if (score.CompareTo(bestScore) > 0)
                (best, bestScore) = (message, score);
        }

        return best is null ? null : _slice.Quote(best);
    }

    // What the awards and the directory read about one member's reactions.
    public (int Given, int Received, int Laughed, double? MedianSeconds, int First) ReactionProfile(ulong userId)
    {
        var facts = _facts.Value;
        var latency = facts.Latency.GetValueOrDefault(userId);
        return (
            _slice.ReactionsByReactor[userId].Count(r => !r.IsSelf),
            _slice.ReactionsByAuthor[userId].Count(r => !r.IsSelf),
            facts.Laughed.GetValueOrDefault(userId),
            latency is { Count: >= 15 } ? WrappedSlice.Median(latency) : null,
            facts.First.GetValueOrDefault(userId));
    }

    // The member's number one emote with the share of all its uses that are theirs.
    public (WrappedEmote? Emote, int Count, double ShareOfEmote) FavouriteEmote(ulong userId)
    {
        var top = _slice.ReactionsByReactor[userId].Where(r => !r.IsSelf)
            .GroupBy(r => r.Emote.Key)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault();
        if (top is null)
            return (null, 0, 0);

        var all = _slice.Reactions.Count(r => !r.IsSelf && r.Emote.Key == top.Key);
        return (top.First().Emote, top.Count(), WrappedSlice.Share(top.Count(), all));
    }

    private static List<WrappedEmoteCountDto> TopEmotes(IEnumerable<WrappedReaction> reactions, int take) =>
        [.. reactions.GroupBy(r => r.Emote.Key)
            .Select(g => new WrappedEmoteCountDto(WrappedSlice.Emote(g.First().Emote), g.Count()))
            .OrderByDescending(e => e.Count)
            .ThenBy(e => e.Emote.Name, StringComparer.Ordinal)
            .Take(take)];

    // ---- People ----

    public WrappedPeopleDto? People(ulong userId)
    {
        if (!_orbits.Value.TryGetValue(userId, out var orbit) || orbit.Count == 0)
            return null;

        var links = _links.Value;
        var top = orbit[0].Score;
        var closest = orbit.Take(5).Select(b => new WrappedBondDto(
            _slice.Member(b.Other),
            Math.Round(b.Score / top, 3),
            b.Kind,
            (int)(links.Replies.GetValueOrDefault((userId, b.Other)) + links.Replies.GetValueOrDefault((b.Other, userId))),
            (int)(links.Mentions.GetValueOrDefault((userId, b.Other)) + links.Mentions.GetValueOrDefault((b.Other, userId))),
            SharedConversations(userId, b.Other),
            (int)links.Given.GetValueOrDefault((userId, b.Other)),
            (int)links.Given.GetValueOrDefault((b.Other, userId)),
            WrappedSlice.Hours(_voice.TogetherSeconds(userId, b.Other)))).ToList();

        // Somebody whose number one this member is, without it being visible from this side.
        var near = orbit.Take(3).Select(b => b.Other).ToHashSet();
        var fan = _orbits.Value
            .Where(o => o.Key != userId && !near.Contains(o.Key) && o.Value.Count > 0 && o.Value[0].Other == userId)
            .Select(o => (o.Key, Given: links.Given.GetValueOrDefault((o.Key, userId))))
            .Where(o => o.Given >= 5)
            .OrderByDescending(o => o.Given).ThenBy(o => o.Key)
            .FirstOrDefault();

        var reach = _people.Value.Count(other => other != userId && Touches(userId, other));
        return new WrappedPeopleDto(
            closest,
            _orbits.Value.TryGetValue(orbit[0].Other, out var theirs) && theirs.Count > 0 && theirs[0].Other == userId,
            fan.Key == 0 ? null : _slice.Member(fan.Key),
            reach,
            Math.Max(0, _people.Value.Count - (_people.Value.Contains(userId) ? 1 : 0)));
    }

    // How many people the member had anything to do with.
    public int Reach(ulong userId) => _people.Value.Count(other => other != userId && Touches(userId, other));

    // The pairs closest to each other from both sides; each person in at most one.
    public IReadOnlyList<WrappedPairDto> Duos()
    {
        var orbits = _orbits.Value;
        var links = _links.Value;
        var pairs = orbits
            .SelectMany(o => o.Value.Where(b => o.Key < b.Other).Select(b => (First: o.Key, Second: b.Other, b.Score)))
            .Select(p => (p.First, p.Second, Back: orbits.GetValueOrDefault(p.Second)?.FirstOrDefault(b => b.Other == p.First)?.Score ?? 0, p.Score))
            .Where(p => p.Back > 0)
            .Select(p => (p.First, p.Second, Strength: Math.Sqrt(p.Score * p.Back)))
            .OrderByDescending(p => p.Strength).ThenBy(p => p.First).ThenBy(p => p.Second)
            .ToList();

        List<WrappedPairDto> duos = [];
        HashSet<ulong> taken = [];
        foreach (var (first, second, strength) in pairs)
        {
            if (taken.Contains(first) || taken.Contains(second))
                continue;

            taken.Add(first);
            taken.Add(second);
            duos.Add(new WrappedPairDto(
                _slice.Member(first),
                _slice.Member(second),
                Math.Round(strength / pairs[0].Strength, 3),
                (int)(links.Replies.GetValueOrDefault((first, second)) + links.Replies.GetValueOrDefault((second, first))),
                (int)(links.Given.GetValueOrDefault((first, second)) + links.Given.GetValueOrDefault((second, first))),
                SharedConversations(first, second),
                WrappedSlice.Hours(_voice.TogetherSeconds(first, second))));
            if (duos.Count == 5)
                break;
        }

        return duos;
    }

    private int SharedConversations(ulong first, ulong second) =>
        _conversations.Value.Count(c => c.Authors.Contains(first) && c.Authors.Contains(second));

    private bool Touches(ulong user, ulong other)
    {
        var links = _links.Value;
        return links.Given.ContainsKey((user, other)) || links.Given.ContainsKey((other, user))
            || links.Near.ContainsKey((user, other)) || links.Near.ContainsKey((other, user))
            || links.Replies.ContainsKey((user, other)) || links.Replies.ContainsKey((other, user))
            || links.Mentions.ContainsKey((user, other)) || links.Mentions.ContainsKey((other, user))
            || _voice.TogetherSeconds(user, other) >= 600;
    }

    // Closeness is a share of the member's attention, pulled towards the other person's share of
    // the whole server and then rewarded for being above it. Without that everybody's closest
    // person is whoever writes the most.
    private Dictionary<ulong, List<Bond>> BuildOrbits()
    {
        var links = _links.Value;
        var people = _people.Value.Order().ToList();
        var weight = people.ToDictionary(p => p, p => _slice.MessageCount(p) + 1.0);
        var allWeight = weight.Values.Sum();

        Dictionary<ulong, List<Bond>> orbits = [];
        foreach (var user in people)
        {
            var others = people.Where(p => p != user).ToList();
            if (others.Count == 0)
                continue;

            (string Kind, double Weight, double Floor, Func<ulong, double> Value)[] components =
            [
                ("reactions", 0.25, 10, o => links.Given.GetValueOrDefault((user, o))),
                ("reactions", 0.15, 10, o => links.Given.GetValueOrDefault((o, user))),
                ("chat", 0.25, 10, o => links.Credit.GetValueOrDefault((user, o))),
                ("replies", 0.10, 5, o => links.Replies.GetValueOrDefault((user, o)) + links.Replies.GetValueOrDefault((o, user))
                    + links.Mentions.GetValueOrDefault((user, o)) + links.Mentions.GetValueOrDefault((o, user))),
                ("voice", 0.20, 120, o => _voice.TogetherSeconds(user, o) / 60),
            ];

            var live = components
                .Select(c => (c.Kind, c.Weight, c.Floor, Values: others.ToDictionary(o => o, c.Value)))
                .Select(c => (c.Kind, c.Weight, c.Floor, c.Values, Total: c.Values.Values.Sum()))
                .Where(c => c.Total >= c.Floor)
                .ToList();
            if (live.Count == 0)
                continue;

            var weights = live.Sum(c => c.Weight);
            List<Bond> bonds = [];
            foreach (var other in others)
            {
                if (live.Sum(c => c.Values[other]) < 2)
                    continue;

                var prior = weight[other] / (allWeight - weight[user]);
                double affinity = 0, lift = 0;
                Dictionary<string, double> kinds = [];
                foreach (var component in live)
                {
                    var share = (component.Values[other] + (5 * prior)) / (component.Total + 5);
                    affinity += component.Weight / weights * share;
                    lift += component.Weight / weights * share / prior;
                    kinds[component.Kind] = kinds.GetValueOrDefault(component.Kind) + (component.Weight * component.Values[other] / component.Total);
                }

                var kind = kinds.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).First().Key;
                bonds.Add(new Bond(other, affinity * Math.Sqrt(Math.Min(lift, 3)), kind));
            }

            orbits[user] = [.. bonds.OrderByDescending(b => b.Score).ThenBy(b => b.Other)];
        }

        return orbits;
    }

    private Links BuildLinks()
    {
        var links = new Links();
        foreach (var reaction in _slice.Reactions)
        {
            if (!reaction.IsSelf)
                Add(links.Given, reaction.ReactorId, reaction.Message.AuthorId, 1);
        }

        // Writing right after somebody in the same channel is talking with them; with three
        // people around, each gets a third.
        HashSet<ulong> near = [];
        foreach (var channel in _channels.Value)
        {
            for (var i = 0; i < channel.Count; i++)
            {
                var message = channel[i];
                near.Clear();
                for (var j = i - 1; j >= 0 && message.CreatedAtUtc - channel[j].CreatedAtUtc <= Nearby; j--)
                {
                    if (channel[j].AuthorId != message.AuthorId)
                        near.Add(channel[j].AuthorId);
                }

                foreach (var other in near)
                {
                    Add(links.Credit, message.AuthorId, other, 1.0 / near.Count);
                    Add(links.Near, message.AuthorId, other, 1);
                }
            }
        }

        foreach (var message in _slice.Messages)
        {
            if (RepliedTo(message) is { } author && author != message.AuthorId && _data.Human(author) is not null)
                Add(links.Replies, message.AuthorId, author, 1);
        }

        foreach (var mention in _data.Mentions)
        {
            var message = mention.Message;
            if (!_slice.Period.Contains(message.CreatedAtUtc) || mention.MentionedUserId == message.AuthorId
                || _data.Human(mention.MentionedUserId) is null)
                continue;

            // The ping Discord adds to a reply is the reply itself, counted above.
            if (RepliedTo(message) == mention.MentionedUserId)
                continue;

            Add(links.Mentions, message.AuthorId, mention.MentionedUserId, 1);
        }

        return links;
    }

    // Mentions a member gave and got, reply pings left out.
    public (int Given, int Received, ulong? MostMentioned, int MostMentionedCount) Mentions(ulong userId)
    {
        var mentions = _links.Value.Mentions;
        var given = mentions.Where(m => m.Key.From == userId).ToList();
        var named = given.Where(m => _data.IsPresentable(m.Key.To)).ToList();
        var top = named.OrderByDescending(m => m.Value).ThenBy(m => m.Key.To).FirstOrDefault();
        return (
            (int)given.Sum(m => m.Value),
            (int)mentions.Where(m => m.Key.To == userId).Sum(m => m.Value),
            named.Count == 0 ? null : top.Key.To,
            (int)top.Value);
    }

    public int RepliesGiven(ulong userId) => (int)_links.Value.Replies.Where(r => r.Key.From == userId).Sum(r => r.Value);

    private ulong? RepliedTo(WrappedMessage message) =>
        message.ReplyToId is { } target && _data.MessageAuthors.TryGetValue(target, out var author) ? author : null;

    private static void Add(Dictionary<(ulong From, ulong To), double> links, ulong from, ulong to, double value) =>
        links[(from, to)] = links.GetValueOrDefault((from, to)) + value;

    private List<Conversation> BuildConversations()
    {
        List<Conversation> conversations = [];
        foreach (var channel in _channels.Value)
        {
            var start = 0;
            for (var i = 1; i <= channel.Count; i++)
            {
                if (i < channel.Count && channel[i].CreatedAtUtc - channel[i - 1].CreatedAtUtc <= ConversationGap)
                    continue;

                HashSet<ulong> authors = [];
                for (var j = start; j < i; j++)
                    authors.Add(channel[j].AuthorId);

                conversations.Add(new Conversation(channel[start].AuthorId, channel[i - 1].AuthorId, authors, i - start));
                start = i;
            }
        }

        return conversations;
    }

    // Two people answering each other turn by turn, nobody else cutting in. A burst of
    // messages by one of them is one turn.
    private List<RallyRun> BuildRallies()
    {
        List<RallyRun> rallies = [];
        foreach (var channel in _channels.Value)
        {
            List<(ulong Author, DateTime StartUtc, DateTime EndUtc)> turns = [];
            foreach (var message in channel)
            {
                if (turns.Count > 0 && turns[^1].Author == message.AuthorId && message.CreatedAtUtc - turns[^1].EndUtc <= BurstGap)
                    turns[^1] = turns[^1] with { EndUtc = message.CreatedAtUtc };
                else
                    turns.Add((message.AuthorId, message.CreatedAtUtc, message.CreatedAtUtc));
            }

            var i = 0;
            while (i < turns.Count - 1)
            {
                var (first, second) = (turns[i].Author, turns[i + 1].Author);
                if (first == second || turns[i + 1].StartUtc - turns[i].EndUtc > Nearby)
                {
                    i++;
                    continue;
                }

                var j = i + 2;
                while (j < turns.Count
                    && turns[j].Author == ((j - i) % 2 == 0 ? first : second)
                    && turns[j].StartUtc - turns[j - 1].EndUtc <= Nearby)
                    j++;

                // A rally is shown with both names, so it takes two accounts that still exist.
                if (j - i >= 6 && _data.IsPresentable(first) && _data.IsPresentable(second))
                    rallies.Add(new RallyRun(first, second, j - i, turns[i].StartUtc, turns[j - 1].EndUtc, channel[0].ChannelId));
                i = j - 1;
            }
        }

        return rallies;
    }

    // An answer: a reply to somebody's message within the hour, or a message right after theirs.
    private List<Response> BuildResponses()
    {
        Dictionary<ulong, WrappedMessage> byId = [];
        foreach (var message in _slice.Messages)
            byId[message.Id] = message;

        List<Response> responses = [];
        foreach (var channel in _channels.Value)
        {
            for (var i = 0; i < channel.Count; i++)
            {
                var message = channel[i];
                if (message.ReplyToId is { } id && byId.TryGetValue(id, out var target) && target.AuthorId != message.AuthorId)
                {
                    var wait = message.CreatedAtUtc - target.CreatedAtUtc;
                    if (wait >= TimeSpan.Zero && wait <= ReplyWindow)
                        responses.Add(new Response(message.AuthorId, target.AuthorId, wait.TotalSeconds));
                    continue;
                }

                if (i > 0 && channel[i - 1].AuthorId != message.AuthorId && message.CreatedAtUtc - channel[i - 1].CreatedAtUtc <= Nearby)
                    responses.Add(new Response(message.AuthorId, channel[i - 1].AuthorId, (message.CreatedAtUtc - channel[i - 1].CreatedAtUtc).TotalSeconds));
            }
        }

        return responses;
    }

    private ReactionFacts BuildFacts()
    {
        var facts = new ReactionFacts();
        foreach (var group in _slice.Reactions.GroupBy(r => r.Message.Id))
        {
            var message = group.First().Message;
            if (group.Any(r => !r.IsSelf && r.Emote.IsLaugh))
                facts.Laughed[message.AuthorId] = facts.Laughed.GetValueOrDefault(message.AuthorId) + 1;

            WrappedReaction? first = null;
            foreach (var reaction in group)
            {
                if (reaction.IsSelf || reaction.AddedAtUtc is not { } at)
                    continue;

                var wait = at - message.CreatedAtUtc;
                if (wait < TimeSpan.Zero || wait > LiveReaction)
                    continue;

                if (!facts.Latency.TryGetValue(reaction.ReactorId, out var waits))
                    facts.Latency[reaction.ReactorId] = waits = [];
                waits.Add(wait.TotalSeconds);
                if (first is null || at < first.AddedAtUtc)
                    first = reaction;
            }

            if (first is not null)
                facts.First[first.ReactorId] = facts.First.GetValueOrDefault(first.ReactorId) + 1;
        }

        // Share of messages somebody laughed at, pulled towards the server's share so that two
        // lucky messages out of ten do not win; only for people with fifty messages.
        var messages = _slice.Messages.Count;
        var usual = messages == 0 ? 0 : facts.Laughed.Values.Sum() / (double)messages;
        foreach (var (author, list) in _slice.ByAuthor)
        {
            if (list.Count >= 50)
                facts.Funny[author] = (facts.Laughed.GetValueOrDefault(author) + (5 * usual)) / (list.Count + 5);
        }

        return facts;
    }

    private sealed record Conversation(ulong Starter, ulong Last, HashSet<ulong> Authors, int Messages);

    private sealed record RallyRun(ulong First, ulong Second, int Turns, DateTime StartUtc, DateTime EndUtc, ulong ChannelId);

    private sealed record Response(ulong Responder, ulong To, double Seconds);

    private sealed record Bond(ulong Other, double Score, string Kind);

    private sealed class Links
    {
        public Dictionary<(ulong From, ulong To), double> Given { get; } = [];
        public Dictionary<(ulong From, ulong To), double> Credit { get; } = [];
        public Dictionary<(ulong From, ulong To), double> Near { get; } = [];
        public Dictionary<(ulong From, ulong To), double> Replies { get; } = [];
        public Dictionary<(ulong From, ulong To), double> Mentions { get; } = [];
    }

    private sealed class ReactionFacts
    {
        public Dictionary<ulong, int> Laughed { get; } = [];
        public Dictionary<ulong, List<double>> Latency { get; } = [];
        public Dictionary<ulong, int> First { get; } = [];
        public Dictionary<ulong, double> Funny { get; } = [];
    }
}
