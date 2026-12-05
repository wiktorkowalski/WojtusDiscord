using System.Text.RegularExpressions;

namespace DiscordEventService.Services.Wrapped;

// Word counts of a set of messages. Every count is "messages that contain the word", never
// occurrences: one pasted wall of text must not decide somebody's word of the year.
internal sealed partial class WrappedCorpus
{
    private WrappedCorpus()
    {
    }

    // Messages containing the word, all authors together.
    public Dictionary<string, int> Words { get; } = [];
    public Dictionary<ulong, Dictionary<string, int>> ByAuthor { get; } = [];
    public Dictionary<ulong, long> AuthorTotals { get; } = [];
    public Dictionary<string, HashSet<ulong>> AuthorsOf { get; } = [];
    public long Total { get; private set; }

    // A message whose words say something about its author: not deleted, not aimed at a bot.
    public static bool Counts(WrappedMessage message) => !message.IsDeleted && !message.ToBot && message.Text.Folded.Length > 0;

    public static WrappedCorpus Build(IEnumerable<WrappedMessage> messages)
    {
        var corpus = new WrappedCorpus();
        HashSet<string> seen = [];
        foreach (var message in messages)
        {
            if (!Counts(message))
                continue;

            if (!corpus.ByAuthor.TryGetValue(message.AuthorId, out var own))
                corpus.ByAuthor[message.AuthorId] = own = [];

            seen.Clear();
            foreach (var word in message.Text.Folded)
            {
                if (!seen.Add(word))
                    continue;

                corpus.Words[word] = corpus.Words.GetValueOrDefault(word) + 1;
                own[word] = own.GetValueOrDefault(word) + 1;
                if (!corpus.AuthorsOf.TryGetValue(word, out var authors))
                    corpus.AuthorsOf[word] = authors = [];
                authors.Add(message.AuthorId);
            }

            corpus.AuthorTotals[message.AuthorId] = corpus.AuthorTotals.GetValueOrDefault(message.AuthorId) + seen.Count;
            corpus.Total += seen.Count;
        }

        return corpus;
    }

    // Words nearly everybody uses: no list of stop words knows a server's own filler.
    public HashSet<string> CommonWords()
    {
        var regulars = AuthorTotals.Where(a => a.Value >= 200).Select(a => a.Key).ToHashSet();
        if (regulars.Count < 4)
            return [];

        return [.. AuthorsOf.Where(w => w.Value.Count(regulars.Contains) >= regulars.Count * 0.7).Select(w => w.Key)];
    }

    // How much more the word belongs to the first group than to the second, as a z-score: the
    // log-odds ratio with an informative Dirichlet prior (Monroe, Colaresi and Quinn, "Fightin'
    // Words"). The prior is the word's rate in the whole history, worth 500 word slots, so a
    // word seen three times cannot beat a word seen sixty times on luck. Half a count goes on
    // top of it: a rare word has next to no prior, and with nothing on the other side its
    // variance would drown any difference, which in a quiet year is every word worth showing.
    public static double LogOdds(int own, long ownTotal, int other, long otherTotal, int prior, long priorTotal)
    {
        const double PriorWeight = 500;
        var alpha = 0.5 + (priorTotal <= 0 ? 0 : prior * PriorWeight / priorTotal);
        var first = Math.Log((own + alpha) / Math.Max(1e-9, ownTotal + PriorWeight - own - alpha));
        var second = Math.Log((other + alpha) / Math.Max(1e-9, otherTotal + PriorWeight - other - alpha));
        var variance = (1 / (own + alpha)) + (1 / (other + alpha));
        return (first - second) / Math.Sqrt(variance);
    }

    public static bool IsLaughWord(string folded) => LaughWord().IsMatch(folded);

    [GeneratedRegex(@"^(?:x+d+|a?(?:ha){2,}h?|(?:he){2,}h?|(?:hi){2,}|lo+l|lmf?ao+|kekw?|lul|rotfl|beka+)$")]
    private static partial Regex LaughWord();
}
