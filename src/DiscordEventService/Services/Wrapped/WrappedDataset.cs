using DiscordEventService.Data.Entities.Core;

namespace DiscordEventService.Services.Wrapped;

// Everything Wrapped reads, for one guild and every year, as plain in-memory facts. The server is
// small (about 32k messages in nine years on prod), so one load serves every period and every
// member; the calculators are pure functions over this object and never touch the database.
//
// Rules applied at load time, so no calculator can forget them:
// - Bots are out: their messages, reactions, voice and presence never count. They stay in Users so
//   a reply to a bot can be told apart from a reply to a person.
// - Hidden channels (WrappedDatasetLoader) are out, with their threads.
// - A thread's messages count for its parent channel.
internal sealed class WrappedDataset
{
    private readonly Lazy<Dictionary<ulong, List<WrappedMessage>>> _messagesByAuthor;
    private readonly Lazy<Dictionary<ulong, List<WrappedReaction>>> _reactionsByMessageId;
    private readonly Lazy<Dictionary<ulong, WrappedMeme>> _memeByMessageId;
    private readonly Lazy<WrappedCorpus> _corpus;

    public WrappedDataset()
    {
        _messagesByAuthor = new(() => Messages!.GroupBy(m => m.AuthorId).ToDictionary(g => g.Key, g => g.ToList()));
        _reactionsByMessageId = new(() => Reactions!.GroupBy(r => r.Message.Id).ToDictionary(g => g.Key, g => g.ToList()));
        _memeByMessageId = new(() => Memes!.GroupBy(m => m.Message.Id).ToDictionary(g => g.Key, g => g.First()));
        _corpus = new(() => WrappedCorpus.Build(Messages!));
    }

    public required DateTime LoadedAtUtc { get; init; }
    public required ulong GuildId { get; init; }
    public required string GuildName { get; init; }
    public required string? GuildIconHash { get; init; }

    public required IReadOnlyDictionary<ulong, WrappedUser> Users { get; init; }
    public required IReadOnlyDictionary<ulong, WrappedChannel> Channels { get; init; }
    public required IReadOnlyList<WrappedGuildEmote> Emotes { get; init; }

    // Sorted by CreatedAtUtc. Human authors only.
    public required IReadOnlyList<WrappedMessage> Messages { get; init; }

    // Author of every stored message, bots included: the target of a reply or a reaction.
    public required IReadOnlyDictionary<ulong, ulong> MessageAuthors { get; init; }

    // One row per reaction that is on the message now (WrappedReactionFolder), by a human, on a
    // message of Messages.
    public required IReadOnlyList<WrappedReaction> Reactions { get; init; }

    public required IReadOnlyList<WrappedMention> Mentions { get; init; }
    public required IReadOnlyList<WrappedEdit> Edits { get; init; }
    public required IReadOnlyList<WrappedTyping> Typing { get; init; }
    public required IReadOnlyList<WrappedMeme> Memes { get; init; }

    // When the bot saw nothing: no duration may run through one of these.
    public required DowntimeWindows Downtime { get; init; }

    // Time in a voice channel, already cut around bot downtime (VoiceTimeline).
    public required IReadOnlyList<VoiceInterval> Voice { get; init; }

    // Games and the Spotify marker, from presence (ActivityTimeline).
    public required IReadOnlyList<ActivitySession> Activities { get; init; }

    public required IReadOnlyList<WrappedDeviceTime> DeviceTime { get; init; }

    // One row per model call the assistant made for somebody.
    public required IReadOnlyList<WrappedBotUsage> BotUsage { get; init; }
    public required IReadOnlyList<WrappedNameChange> NameChanges { get; init; }
    public required IReadOnlyList<WrappedPollVote> PollVotes { get; init; }

    // First instant with voice / presence data: a slide about them says "since" when it is
    // inside the period.
    public required DateTime? VoiceTrackedFromUtc { get; init; }
    public required DateTime? PresenceTrackedFromUtc { get; init; }

    public int FirstYear => Messages.Count == 0 ? WrappedPeriod.ToLocal(LoadedAtUtc).Year : Messages[0].Local.Year;

    public int LastYear => WrappedPeriod.ToLocal(LoadedAtUtc).Year;

    // Every message of an author, in time order, whatever the period.
    public IReadOnlyDictionary<ulong, List<WrappedMessage>> MessagesByAuthor => _messagesByAuthor.Value;

    public IReadOnlyDictionary<ulong, List<WrappedReaction>> ReactionsByMessageId => _reactionsByMessageId.Value;

    // The first indexed meme image of a message.
    public IReadOnlyDictionary<ulong, WrappedMeme> MemeByMessageId => _memeByMessageId.Value;

    // Word counts of the whole history: the prior every "whose word is it" score leans on.
    public WrappedCorpus Corpus => _corpus.Value;

    public IReadOnlyList<WrappedMessage> AllOf(ulong userId) => MessagesByAuthor.GetValueOrDefault(userId) ?? [];

    public WrappedUser? Human(ulong id) => Users.TryGetValue(id, out var user) && !user.IsBot ? user : null;

    // Somebody a list of people may name: a human whose account still exists.
    public bool IsPresentable(ulong id) => Human(id) is { IsDeleted: false };
}

internal sealed record WrappedUser(
    ulong Id, string Username, string? GlobalName, string? Nickname, string? AvatarHash, bool IsBot, DateTime? JoinedAtUtc)
{
    // What the server shows next to a message.
    public string DisplayName => Nickname ?? GlobalName ?? Username;

    // Discord renames a deleted account to "deleted_user_<hex>" (older ones: "Deleted User", with
    // or without a hex tail). What it wrote still counts; a title for it, or a place among
    // somebody's people, would be for nobody.
    public bool IsDeleted => IsDeletedName(Username) || IsDeletedName(GlobalName);

    private static bool IsDeletedName(string? name) =>
        name is not null
        && (name.StartsWith("deleted_user_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Deleted User", StringComparison.OrdinalIgnoreCase));
}

// HomeId = the channel a message counts for: the parent of a thread, the channel itself otherwise.
internal sealed record WrappedChannel(ulong Id, string Name, ChannelType Type, ulong HomeId, bool IsNsfw)
{
    // A voice channel has a text chat of its own, and its messages are counted like any other's.
    public bool IsVoice => Type is ChannelType.Voice or ChannelType.Stage;
}

internal sealed record WrappedGuildEmote(ulong Id, string Name, bool IsAnimated, bool IsDeleted)
{
    // Discord snowflakes carry their creation time.
    public DateTime CreatedAtUtc => WrappedDatasetLoader.SnowflakeTime(Id);
}

internal sealed class WrappedMessage
{
    public required ulong Id { get; init; }
    public required ulong AuthorId { get; init; }

    // Rolled up to the parent for a thread; SourceChannelId is where the message really is (jump link).
    public required ulong ChannelId { get; init; }
    public required ulong SourceChannelId { get; init; }
    public required DateTime CreatedAtUtc { get; init; }

    // Guild-local wall clock of CreatedAtUtc, computed once: every bucket (hour, day, month) reads it.
    public required DateTime Local { get; init; }
    public required string Content { get; init; }
    public ulong? ReplyToId { get; init; }
    public bool HasAttachments { get; init; }
    public bool HasEmbeds { get; init; }
    public bool IsDeleted { get; init; }
    public bool IsEdited { get; init; }

    // Said to a bot (a ping, a reply, a command, a message in the assistant's thread): it counts as
    // a message, but not as the author's vocabulary and not as talking with anybody.
    public bool ToBot { get; init; }

    // Words, laughs and links of the content; empty for a deleted message, which is never read.
    public required MessageText Text { get; init; }

    // The day a message belongs to for "busiest day" and streaks: it turns over at 05:00, so a
    // night that runs past midnight stays one day.
    public DateOnly Day => DateOnly.FromDateTime(Local.AddHours(-5));
}

// Key: the id of a custom emote (a rename keeps it), the character(s) of a Unicode one.
internal sealed record WrappedEmote(string Name, ulong? Id, bool IsAnimated)
{
    public string Key => Id is { } id ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : Name;

    public bool IsLaugh => Id is null ? WrappedText.LaughEmoji.Contains(Name) : WrappedText.IsLaughEmoteName(Name);

    // reaction_events stores 0, not null, as the id of a Unicode emoji (DiscordEmoji.Id).
    public static WrappedEmote From(string name, ulong? id, bool isAnimated) => new(name, id is > 0 ? id : null, isAnimated);
}

// AddedAtUtc: the real time of a reaction the bot saw live; null for one known from a backfill
// only. A reaction counts for the year of its message, so both kinds land in the same year.
internal sealed record WrappedReaction(WrappedMessage Message, ulong ReactorId, WrappedEmote Emote, DateTime? AddedAtUtc)
{
    public bool IsSelf => ReactorId == Message.AuthorId;
}

internal sealed record WrappedMention(WrappedMessage Message, ulong MentionedUserId);

internal sealed record WrappedEdit(WrappedMessage Message, DateTime EditedAtUtc);

internal sealed record WrappedTyping(ulong UserId, ulong ChannelId, DateTime StartedAtUtc);

// One indexed meme image (meme_index) with its newest annotation, the one the search shows.
internal sealed record WrappedMeme(
    WrappedMessage Message, ulong AttachmentId, string? ContentHash,
    IReadOnlyList<string> Templates, IReadOnlyList<string> Tags, string? Franchise, string? Source, MemeImageKind? ImageKind);

internal readonly record struct VoiceInterval(
    ulong UserId, ulong ChannelId, DateTime StartUtc, DateTime EndUtc, bool Muted, bool Deafened, bool Streaming, bool Video)
{
    public double Seconds => (EndUtc - StartUtc).TotalSeconds;
}

// ActiveSeconds: the part with the desktop client not idle, i.e. somebody at the keyboard.
internal sealed record ActivitySession(
    ulong UserId, string Name, int Type, DateTime StartUtc, DateTime EndUtc, double Seconds, double ActiveSeconds);

// Seconds online per device in one local year, from presence.
internal sealed record WrappedDeviceTime(ulong UserId, int Year, double DesktopSeconds, double MobileSeconds, double WebSeconds, double OnlineSeconds);

// A question to the assistant is one (ConversationId, TurnIndex); it can take several model calls.
internal sealed record WrappedBotUsage(ulong UserId, DateTime AtUtc, Guid ConversationId, int TurnIndex, double CostUsd, long Tokens);

internal sealed record WrappedNameChange(ulong UserId, DateTime ChangedAtUtc, string? Before, string? After);

internal sealed record WrappedPollVote(ulong UserId, DateTime AtUtc);
