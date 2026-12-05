using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// Memes, the small confessions (edits, ghost typing, name changes) and the bot's own year.
internal sealed class WrappedExtrasStats
{
    // Discord repeats "is typing" about every ten seconds while somebody types.
    private static readonly TimeSpan TypingBeat = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan TypingTail = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan SendGrace = TimeSpan.FromSeconds(20);

    // Links to Discord itself are attachments and jump links, not somebody's favourite site.
    private static readonly HashSet<string> OwnDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com", "discordapp.com", "cdn.discordapp.com", "media.discordapp.net", "discord.gg",
    };

    private readonly WrappedSlice _slice;
    private readonly WrappedDataset _data;
    private readonly WrappedSocialStats _social;
    private readonly WrappedTextStats _text;
    private readonly Lazy<Dictionary<string, ulong>> _firstByHash;
    private readonly Lazy<Dictionary<ulong, double>> _posters;

    public WrappedExtrasStats(WrappedSlice slice, WrappedSocialStats social, WrappedTextStats text)
    {
        _slice = slice;
        _data = slice.Data;
        _social = social;
        _text = text;
        _firstByHash = new(() => _data.Memes
            .Where(m => m.ContentHash is not null)
            .GroupBy(m => m.ContentHash!)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Message.CreatedAtUtc).ThenBy(m => m.AttachmentId).First().AttachmentId));
        _posters = new(() => slice.Memes.GroupBy(m => m.Message.AuthorId)
            .Where(g => g.Count() >= 3)
            .ToDictionary(g => g.Key, g => (double)g.Count()));
    }

    // Meme images per member, for the ones with at least three.
    public IReadOnlyDictionary<ulong, double> Posters => _posters.Value;

    // ---- Memes ----

    public WrappedMemesDto? Memes(ulong userId)
    {
        var own = _slice.Memes.Where(m => m.Message.AuthorId == userId).ToList();
        if (own.Count < 3)
            return null;

        return new WrappedMemesDto(
            own.Count,
            WrappedSlice.Rank(_posters.Value, userId),
            _posters.Value.Count,
            own.Select(m => m.Message.Id).Distinct().Sum(id => _slice.ReactionsByMessage[id].Count(r => !r.IsSelf)),
            TopMeme(own),
            Labels(own.SelectMany(m => m.Templates), 3),
            Labels(own.SelectMany(m => m.Tags), 5),
            Labels(own.Where(m => m.Franchise is not null).Select(m => m.Franchise!), 1).FirstOrDefault()?.Label,
            Reposts(own));
    }

    public WrappedServerMemesDto? ServerMemes()
    {
        if (_slice.Memes.Count < 10)
            return null;

        return new WrappedServerMemesDto(
            _slice.Memes.Count,
            [.. _posters.Value.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(5).Select(p => new WrappedPersonValueDto(_slice.Member(p.Key), p.Value))],
            TopMeme(_slice.Memes),
            Labels(_slice.Memes.SelectMany(m => m.Templates), 5),
            Labels(_slice.Memes.SelectMany(m => m.Tags), 8),
            Labels(_slice.Memes.Where(m => m.Franchise is not null).Select(m => m.Franchise!), 5),
            Reposts(_slice.Memes));
    }

    // Memes somebody had already posted before, by the hash of the image.
    public int Reposts(IEnumerable<WrappedMeme> memes) =>
        memes.Count(m => m.ContentHash is not null && _firstByHash.Value.TryGetValue(m.ContentHash, out var first) && first != m.AttachmentId);

    public int Reposts(ulong userId) => Reposts(_slice.Memes.Where(m => m.Message.AuthorId == userId));

    private WrappedQuoteDto? TopMeme(IEnumerable<WrappedMeme> memes)
    {
        var top = memes
            .Where(m => _slice.Quotable(m.Message))
            .Select(m => (m.Message, Reactors: _slice.ReactionsByMessage[m.Message.Id].Where(r => !r.IsSelf).Select(r => r.ReactorId).Distinct().Count()))
            .Where(m => m.Reactors >= 2)
            .OrderByDescending(m => m.Reactors).ThenBy(m => m.Message.CreatedAtUtc)
            .FirstOrDefault();
        return top.Message is null ? null : _slice.Quote(top.Message);
    }

    private static List<WrappedLabelCountDto> Labels(IEnumerable<string> labels, int take) =>
        [.. labels.Where(l => !string.IsNullOrWhiteSpace(l))
            .GroupBy(l => l.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 2)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(take)
            .Select(g => new WrappedLabelCountDto(g.Key, g.Count()))];

    // ---- Quirks ----

    public WrappedQuirksDto Quirks(ulong userId)
    {
        var messages = _slice.Of(userId);
        var edits = _data.Edits
            .Where(e => e.Message.AuthorId == userId && _slice.Period.Contains(e.EditedAtUtc))
            .GroupBy(e => e.Message.Id)
            .Select(g => g.Count())
            .ToList();

        var (questions, cost) = BotUse(userId);
        var names = _data.NameChanges
            .Where(n => n.UserId == userId && _slice.Period.Contains(n.ChangedAtUtc))
            .OrderBy(n => n.ChangedAtUtc)
            .ToList();
        var (mentionsGiven, mentionsReceived, mostMentioned, mostMentionedCount) = _social.Mentions(userId);

        var domain = messages.Where(m => !m.IsDeleted)
            .SelectMany(m => m.Text.Domains.Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(d => !OwnDomains.Contains(d))
            .GroupBy(d => d, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault();

        // Reactions put in this period under messages at least a year old: somebody went digging.
        var old = _data.Reactions
            .Where(r => r.ReactorId == userId && r.AddedAtUtc is { } at && _slice.Period.Contains(at) && at - r.Message.CreatedAtUtc >= TimeSpan.FromDays(365))
            .ToList();

        return new WrappedQuirksDto(
            edits.Sum(),
            edits.Count == 0 ? 0 : edits.Max(),
            messages.Count(m => m.IsDeleted),
            Typing(userId),
            questions,
            Math.Round(cost, 2),
            names.Count,
            [.. names.Select(n => n.After).Prepend(names.FirstOrDefault()?.Before).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().Take(6)],
            mentionsGiven,
            mentionsReceived,
            mostMentioned is { } id && mostMentionedCount >= 3 ? new WrappedPersonValueDto(_slice.Member(id), mostMentionedCount) : null,
            _data.PollVotes.Count(v => v.UserId == userId && _slice.Period.Contains(v.AtUtc)),
            domain is not null && domain.Count() >= 3 ? domain.Key.ToLowerInvariant() : null,
            domain is not null && domain.Count() >= 3 ? domain.Count() : 0,
            _text.StyleProfile(userId).Caps,
            old.Count,
            old.Count == 0 ? null : old.Min(r => r.Message.Local.Year),
            messages.Sum(m => m.Text.CustomEmotes));
    }

    // Questions to the assistant (one per turn, however many model calls it took) and their cost.
    public (int Questions, double CostUsd) BotUse(ulong userId)
    {
        var usage = _data.BotUsage.Where(u => u.UserId == userId && _slice.Period.Contains(u.AtUtc)).ToList();
        return (usage.Select(u => (u.ConversationId, u.TurnIndex)).Distinct().Count(), usage.Sum(u => u.CostUsd));
    }

    public int Edits(ulong userId) => _data.Edits.Count(e => e.Message.AuthorId == userId && _slice.Period.Contains(e.EditedAtUtc));

    // "Is typing..." that ended in nothing, and the longest wind-up for the shortest message.
    private WrappedGhostTypingDto? Typing(ulong userId)
    {
        var typing = _data.Typing
            .Where(t => t.UserId == userId && _slice.Period.Contains(t.StartedAtUtc))
            .OrderBy(t => t.ChannelId).ThenBy(t => t.StartedAtUtc)
            .ToList();
        if (typing.Count == 0)
            return null;

        // One attempt: typing in one channel with pauses of at most two minutes.
        List<(ulong ChannelId, DateTime StartUtc, DateTime EndUtc)> attempts = [];
        foreach (var beat in typing)
        {
            if (attempts.Count > 0 && attempts[^1].ChannelId == beat.ChannelId && beat.StartedAtUtc - attempts[^1].EndUtc <= TypingPause)
                attempts[^1] = attempts[^1] with { EndUtc = beat.StartedAtUtc + TypingTail };
            else
                attempts.Add((beat.ChannelId, beat.StartedAtUtc, beat.StartedAtUtc + TypingTail));
        }

        if (attempts.Count < 10)
            return null;

        var sent = _slice.Of(userId).GroupBy(m => m.SourceChannelId).ToDictionary(g => g.Key, g => g.ToList());
        var ghosts = 0;
        double longestGhost = 0;
        double? record = null;
        string? recordContent = null;
        foreach (var (channelId, startUtc, endUtc) in attempts)
        {
            var message = sent.GetValueOrDefault(channelId)?.FirstOrDefault(m => m.CreatedAtUtc >= startUtc && m.CreatedAtUtc <= endUtc + SendGrace);
            if (message is null)
            {
                // A lone beat is a slip of the finger, not a message somebody gave up on.
                if (endUtc - startUtc > TypingBeat)
                {
                    ghosts++;
                    longestGhost = Math.Max(longestGhost, (endUtc - startUtc).TotalSeconds);
                }

                continue;
            }

            var seconds = (message.CreatedAtUtc - startUtc).TotalSeconds;
            if (seconds >= 45 && seconds > (record ?? 0) && !message.HasAttachments && _slice.Quotable(message)
                && message.Text.Plain.Length is >= 1 and <= 15 && !WrappedText.IsSensitive(message.Text.Folded))
                (record, recordContent) = (Math.Round(seconds), message.Text.Plain);
        }

        return new WrappedGhostTypingDto(attempts.Count, ghosts, Math.Round(longestGhost), record, recordContent);
    }

    // ---- The bot ----

    public WrappedBotDto? Bot()
    {
        var outages = _data.Downtime.EndingAfter(_slice.Period.FromUtc)
            .TakeWhile(w => w.StartUtc < _slice.Period.ToUtc)
            .Select(w => new TimeRange(
                w.StartUtc < _slice.Period.FromUtc ? _slice.Period.FromUtc : w.StartUtc,
                w.EndUtc > _slice.Period.ToUtc ? _slice.Period.ToUtc : w.EndUtc))
            .Where(w => w.Seconds >= 60)
            .ToList();

        var usage = _data.BotUsage.Where(u => _slice.Period.Contains(u.AtUtc)).ToList();
        var questions = usage.Select(u => (u.UserId, u.ConversationId, u.TurnIndex)).Distinct().ToList();
        if (outages.Count == 0 && questions.Count == 0)
            return null;

        var asker = questions.GroupBy(q => q.UserId)
            .Where(g => _data.Human(g.Key) is not null)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .FirstOrDefault();
        return new WrappedBotDto(
            WrappedSlice.Hours(outages.Sum(w => w.Seconds)),
            outages.Count,
            outages.Count == 0 ? 0 : Math.Round(outages.Max(w => w.Seconds) / 60, 1),
            questions.Count,
            Math.Round(usage.Sum(u => u.CostUsd), 2),
            asker is not null && asker.Count() >= 3 ? new WrappedPersonValueDto(_slice.Member(asker.Key), asker.Count()) : null);
    }
}
