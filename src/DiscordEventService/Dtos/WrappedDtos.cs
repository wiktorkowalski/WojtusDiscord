namespace DiscordEventService.Dtos;

// Wojtuś Wrapped: the yearly recap. One server story and one personal story per period
// ("2026", ..., or "all"). A section that has too little data behind it is null (or an empty
// list) and the page skips its slide, so every threshold lives on the server.
// Times are UTC instants; "Local*" fields are guild-local (Europe/Warsaw) wall clock values.

// ---- Shared ----

public sealed record WrappedGuildDto(ulong Id, string Name, string? IconHash);

public sealed record WrappedMemberDto(ulong Id, string Name, string? AvatarHash);

public sealed record WrappedPeriodDto(
    string Key,
    int? Year,
    DateTime FromUtc,
    DateTime ToUtc,
    bool IsComplete,
    DateTime? VoiceTrackedFromUtc,
    DateTime? PresenceTrackedFromUtc);

public sealed record WrappedYearDto(int Year, int Messages, int Authors, bool IsComplete);

public sealed record WrappedIndexDto(
    WrappedGuildDto Guild,
    IReadOnlyList<WrappedYearDto> Years,
    string DefaultPeriod,
    DateTime GeneratedAtUtc,
    WrappedAccessDto Access);

// What the viewer of this request gets. OpenToMembers: the premiere is behind us, every member of
// the guild can open Wrapped (false = a preview for admins). SeesEveryone: the viewer may open
// anybody's personal story, not only their own. OwnerOnly: nobody but its owner can open a
// personal story, so a slide may promise that.
public sealed record WrappedAccessDto(bool OpenToMembers, bool SeesEveryone, bool OwnerOnly);

// Id null = a Unicode emoji, and Name is the character itself.
public sealed record WrappedEmoteDto(string Name, ulong? Id, bool IsAnimated);

public sealed record WrappedEmoteCountDto(WrappedEmoteDto Emote, int Count);

public sealed record WrappedLabelCountDto(string Label, double Value);

public sealed record WrappedPersonValueDto(WrappedMemberDto Member, double Value);

// A message a slide may show. Content has mentions and custom emotes rendered as text.
// MemeAttachmentId: set when the message carries an indexed meme image (the thumbnail endpoint serves it).
// Emotes: the custom emotes the content names as ":name:", so a slide can draw them.
public sealed record WrappedQuoteDto(
    ulong MessageId,
    ulong ChannelId,
    string ChannelName,
    WrappedMemberDto Author,
    DateTime CreatedAtUtc,
    string Content,
    bool HasAttachments,
    ulong? MemeAttachmentId,
    int Reactors,
    IReadOnlyList<WrappedEmoteCountDto> Reactions,
    IReadOnlyList<WrappedEmoteDto> Emotes);

public sealed record WrappedDirectoryEntryDto(WrappedMemberDto Member, int Messages, double VoiceHours, string? AwardTitle);

// ---- Volume, history, calendar ----

public sealed record WrappedVolumeDto(
    int Messages,
    int Rank,
    int Authors,
    double ShareOfServer,
    int Words,
    int Characters,
    int ActiveDays,
    int Replies,
    int Attachments,
    int Links,
    int Questions,
    int? PreviousMessages);

public sealed record WrappedServerVolumeDto(
    int Messages,
    int Authors,
    int Words,
    int ActiveDays,
    int Channels,
    int Reactions,
    double VoiceHours,
    int? PreviousMessages,
    int? PreviousAuthors);

// Verdict: "record" | "bestSince" | "debut" | "peak" | "steady". VerdictYear: the year the
// verdict talks about (the old record, the year this one beats back to, the peak).
public sealed record WrappedHistoryDto(
    IReadOnlyList<WrappedHistoryYearDto> Years,
    string Verdict,
    int? VerdictYear,
    int AllTimeMessages,
    int AllTimeRank);

// Label: an "epoch" of the server story ("origins" | "drought" | "golden" | "revival" |
// "hangover" | "era"); null in a personal history.
public sealed record WrappedHistoryYearDto(
    int Year,
    int Messages,
    int ServerMessages,
    int Authors,
    string? Label,
    WrappedMemberDto? TopAuthor,
    string? TopChannel,
    WrappedEmoteDto? TopEmote,
    double NightShare);

// BestMonth: 1-12, the month with the most messages. BestMonthShare: for the server, that
// month's share of the period; for a member, their share of what the server wrote that month.
public sealed record WrappedMonthsDto(
    IReadOnlyList<int> Counts,
    IReadOnlyList<int> ServerCounts,
    int? BestMonth,
    double BestMonthShare,
    string? BusiestDayLocal,
    int BusiestDayCount);

// Heatmap: 7 x 24, Monday first, row-major. Label: "work" (Mon-Fri 8-16) | "night" (0-5) |
// "weekend" | "evening" (Mon-Fri from 18) | "everywhere". LabelShare is the share of messages in
// that part of the week and LabelLift how many times more that is than the server's share; for
// "everywhere" LabelShare is the share of the day's 24 hours with at least one message.
public sealed record WrappedRhythmDto(
    IReadOnlyList<int> Heatmap,
    int PeakHour,
    int PeakWeekday,
    string Label,
    double LabelShare,
    double LabelLift,
    double NightShare,
    double WorkShare,
    double MeanHour,
    string? LatestNightLocal);

public sealed record WrappedStreakDto(
    int LongestStreakDays,
    string? StreakStartLocal,
    string? StreakEndLocal,
    int ActiveDays,
    int ActiveWeeks,
    int Weeks,
    int? ComebackGapDays,
    string? ComebackLocal);

// IsVoice: the text chat of a voice channel, which Discord does not write with a "#".
public sealed record WrappedChannelStatDto(ulong Id, string Name, bool IsVoice, int Messages, double Share, double ShareOfChannel);

public sealed record WrappedTenureDto(
    DateTime? FirstMessageUtc,
    DateTime? JoinedAtUtc,
    DateTime AccountCreatedUtc,
    int TenureRank,
    int TenureOf,
    int CohortYear,
    IReadOnlyList<WrappedMemberDto> Cohort,
    WrappedQuoteDto? FirstMessage);

// ---- Text ----

public sealed record WrappedSignatureWordDto(string Word, int Count, double Multiplier, bool OnlyYou);

// Scope: "year" | "all" (the period had too little text, so the whole history was used).
public sealed record WrappedWordsDto(
    string Scope,
    IReadOnlyList<WrappedSignatureWordDto> Signature,
    int Vocabulary,
    string? Opener,
    double OpenerShare,
    string? Echo,
    int EchoCount);

// Faction: "xD" | "XD" | "xd" | "Xd" | "haha" | "lol" | "beka" | "emoji" | "emoticon".
public sealed record WrappedLaughDto(
    string Faction,
    int LaughMessages,
    double LaughRate,
    IReadOnlyList<WrappedLabelCountDto> Factions,
    string? LongestLaugh,
    string? LongestLaughLocal);

public sealed record WrappedLaughParliamentDto(
    int LaughMessages,
    IReadOnlyList<WrappedLaughSeatsDto> Factions,
    IReadOnlyList<WrappedLabelCountDto> ByYear);

public sealed record WrappedLaughSeatsDto(string Faction, int Messages, int Seats);

// Label: "guardian" | "sometimes" | "rarely" | "nokia".
public sealed record WrappedDiacriticsDto(
    string Scope,
    double Share,
    int WithDiacritics,
    int Without,
    string HeroBare,
    string HeroProper,
    int HeroBareCount,
    int HeroProperCount,
    string Label,
    double ServerShare);

public sealed record WrappedSwearsDto(
    int Total,
    double Per100,
    int Rank,
    int RankedAuthors,
    IReadOnlyList<WrappedLabelCountDto> Roots,
    int DistinctForms,
    string? FavouriteForm,
    double? CommaShare,
    bool CleanRecord);

// Archetype: "essayist" | "machineGun" | "telegraphist" | "sniper" | "narrator".
// Trait: "endDot" | "ellipsis" | "capsLock" | "stretch" | "noPunctuation" | "exclamation" | null.
public sealed record WrappedStyleDto(
    string Archetype,
    int MedianLength,
    double MeanRun,
    string? Trait,
    double TraitShare,
    int LongestMessageLength,
    string? LongestMessageLocal,
    int MonologueMessages,
    string? MonologueLocal,
    string? StretchWord,
    int StretchLength);

// WordOfYearRunnersUp: up to two words next in line, empty without a word of the year.
public sealed record WrappedServerWordsDto(
    string? WordOfYear,
    int WordOfYearMessages,
    int WordOfYearAuthors,
    IReadOnlyList<string> WordOfYearRunnersUp,
    IReadOnlyList<string?> MonthWords,
    int Words,
    double SwearsPer100,
    IReadOnlyList<WrappedLabelCountDto> Greetings);

// ---- Reactions ----

public sealed record WrappedReactionsDto(
    int Given,
    int Received,
    int DistinctEmotes,
    IReadOnlyList<WrappedEmoteCountDto> TopGiven,
    IReadOnlyList<WrappedEmoteCountDto> TopReceived,
    WrappedPersonValueDto? Fan,
    WrappedPersonValueDto? Idol,
    double LaughRate,
    int LaughRank,
    int SelfReactions,
    double? MedianReactionSeconds,
    int FirstReactions);

// "Guess your number one emote": Options in a fixed shuffled order, Answer = index of the right one.
public sealed record WrappedEmoteQuizDto(IReadOnlyList<WrappedEmoteDto> Options, int Answer, int AnswerCount);

public sealed record WrappedServerReactionsDto(
    int Total,
    int DistinctEmotes,
    IReadOnlyList<WrappedEmoteCountDto> TopEmotes,
    IReadOnlyList<WrappedPersonValueDto> TopGivers,
    IReadOnlyList<WrappedPersonValueDto> TopReceivers,
    WrappedPersonValueDto? Funniest,
    WrappedPersonValueDto? FastestFinger);

// ---- People ----

// Bond: what the pair is mostly made of ("chat" | "replies" | "reactions" | "voice").
public sealed record WrappedBondDto(
    WrappedMemberDto Member,
    double Closeness,
    string Bond,
    int Replies,
    int Mentions,
    int Chats,
    int ReactionsGiven,
    int ReactionsReceived,
    double VoiceHours);

public sealed record WrappedPeopleDto(
    IReadOnlyList<WrappedBondDto> Orbit,
    bool Mutual,
    WrappedMemberDto? SecretFan,
    int Reach,
    int ReachOf);

public sealed record WrappedPairDto(
    WrappedMemberDto First,
    WrappedMemberDto Second,
    double Strength,
    int Replies,
    int Reactions,
    int Chats,
    double VoiceHours);

public sealed record WrappedRallyDto(
    WrappedMemberDto First,
    WrappedMemberDto Second,
    int Turns,
    double Minutes,
    string ChannelName,
    string Local);

public sealed record WrappedConversationsDto(
    int Started,
    int Joined,
    WrappedMemberDto? Summoned,
    double SummonedRate,
    int LastWords,
    WrappedRallyDto? Rally,
    double? MedianReplySeconds,
    WrappedPersonValueDto? FastestResponder);

// The biggest session of the period: everybody writing with gaps of at most 30 minutes.
// Series: messages per 5 minutes from the start.
// Authors: everybody who wrote in it. People: the ones who wrote the most, by name.
public sealed record WrappedSessionDto(
    DateTime StartUtc,
    DateTime EndUtc,
    int Messages,
    int Authors,
    IReadOnlyList<WrappedPersonValueDto> People,
    string TopChannel,
    IReadOnlyList<string> Words,
    IReadOnlyList<int> Series,
    WrappedQuoteDto? Hit);

// ---- Voice ----

public sealed record WrappedSittingDto(
    DateTime StartUtc,
    DateTime EndUtc,
    double Hours,
    IReadOnlyList<WrappedMemberDto> With);

public sealed record WrappedVoiceDto(
    double Hours,
    int Rank,
    int RankOf,
    int Days,
    int Sittings,
    WrappedSittingDto? Longest,
    string? FavouriteChannel,
    double FavouriteChannelHours,
    WrappedPersonValueDto? Partner,
    double PartnerShare,
    bool PartnerMutual,
    double SharedHours,
    double AloneHours,
    double MutedShare,
    double DeafenedShare,
    double StreamingHours,
    double VideoHours,
    double NightHours,
    int Opened,
    int Closed,
    double WaitedMinutes,
    double LongestWaitMinutes,
    int BiggestGathering,
    double AfkChannelHours);

public sealed record WrappedVoiceLaneDto(WrappedMemberDto Member, IReadOnlyList<double> Spans);

// One night on voice as lanes: Spans are [start, end, start, end, ...] in minutes from StartUtc.
public sealed record WrappedVoiceNightDto(
    DateTime StartUtc,
    DateTime EndUtc,
    double PersonHours,
    int Peak,
    IReadOnlyList<WrappedVoiceLaneDto> Lanes);

// Size: how many sat there at once. People: the ones of them a slide can name.
public sealed record WrappedGatheringDto(DateTime AtUtc, string ChannelName, int Size, IReadOnlyList<WrappedMemberDto> People);

// The weekly slot when the server most reliably ends up on voice. Weekday: 0 = Monday.
public sealed record WrappedRitualDto(int Weekday, int Hour, int Hits, int Weeks, IReadOnlyList<WrappedMemberDto> Regulars);

public sealed record WrappedServerVoiceDto(
    double PersonHours,
    int People,
    IReadOnlyList<WrappedPersonValueDto> TopPeople,
    IReadOnlyList<WrappedLabelCountDto> TopChannels,
    WrappedGatheringDto? BiggestGathering,
    WrappedPersonValueDto? LongestSitting,
    WrappedSittingDto? LongestSittingDetails,
    WrappedPairDto? TopPair,
    WrappedVoiceNightDto? Night,
    WrappedRitualDto? Ritual);

// ---- Games, music, devices ----

// Players: everybody with half an hour in the game; in the server's list, the people with two
// active hours in it, which is what that list is ordered by.
public sealed record WrappedGameDto(string Name, double Hours, double ActiveHours, int Days, int Players);

// Loyalty: "monogamy" | "hopper" | "collector".
public sealed record WrappedGamesDto(
    double ActiveHours,
    double TotalHours,
    int Games,
    IReadOnlyList<WrappedGameDto> Top,
    string Loyalty,
    double TopShare,
    WrappedGameDto? AfkGame,
    string? LongestSessionGame,
    double LongestSessionHours,
    string? LateNightGame,
    string? LateNightLocal,
    int LateNights,
    WrappedPersonValueDto? CoPlayer,
    string? CoPlayGame,
    IReadOnlyList<string> PlayedOnce);

// Size: how many played at once. Players: the ones of them a slide can name.
public sealed record WrappedSquadDto(string Game, DateTime AtUtc, int Size, IReadOnlyList<WrappedMemberDto> Players);

public sealed record WrappedServerGamesDto(
    double ActiveHours,
    int Games,
    int Players,
    IReadOnlyList<WrappedGameDto> Top,
    WrappedSquadDto? Squad,
    WrappedPersonValueDto? TopPlayer);

// EstimatedTracks: the hours at three and a half minutes a song (presence does not say what plays).
public sealed record WrappedListeningDto(double Hours, int Days, int Sessions, double LongestHours, int? EstimatedTracks, int Rank, int RankOf);

// Shares of the time with any client online. Label: "phone" | "desktop" | "both" | "browser".
public sealed record WrappedDevicesDto(double OnlineHours, double DesktopShare, double MobileShare, double WebShare, string Label);

// ---- Memes ----

public sealed record WrappedMemesDto(
    int Posted,
    int Rank,
    int RankOf,
    int ReactionsReceived,
    WrappedQuoteDto? Top,
    IReadOnlyList<WrappedLabelCountDto> Templates,
    IReadOnlyList<WrappedLabelCountDto> Tags,
    string? Franchise,
    int Reposts);

public sealed record WrappedServerMemesDto(
    int Posted,
    IReadOnlyList<WrappedPersonValueDto> TopPosters,
    WrappedQuoteDto? Top,
    IReadOnlyList<WrappedLabelCountDto> Templates,
    IReadOnlyList<WrappedLabelCountDto> Tags,
    IReadOnlyList<WrappedLabelCountDto> Franchises,
    int Reposts);

// ---- Odds and ends ----

public sealed record WrappedGhostTypingDto(int Attempts, int Ghosts, double LongestGhostSeconds, double? RecordSeconds, string? RecordContent);

public sealed record WrappedQuirksDto(
    int Edits,
    int MostEditsOnOneMessage,
    int Deleted,
    WrappedGhostTypingDto? Typing,
    int BotQuestions,
    double BotCostUsd,
    int NameChanges,
    IReadOnlyList<string> Names,
    int MentionsGiven,
    int MentionsReceived,
    WrappedPersonValueDto? MostMentioned,
    int PollVotes,
    string? TopDomain,
    int TopDomainCount,
    int CapsMessages,
    int OldReactions,
    int? OldestReactionYear,
    int EmotesInText);

public sealed record WrappedMilestoneDto(int Number, DateTime AtUtc, WrappedMemberDto Author, WrappedQuoteDto? Quote);

public sealed record WrappedMilestonesDto(
    IReadOnlyList<WrappedMilestoneDto> Reached,
    int Total,
    int Next,
    DateTime? NextEstimateUtc);

// Kind: "hour" | "day" | "turnout" | "streak" | "reactors" | "season" | "flood".
public sealed record WrappedRecordDto(string Kind, int Value, string? Local, WrappedMemberDto? Member, bool IsNew, int? BestInPeriod);

public sealed record WrappedCohortDto(int Year, int Size, int Active, double Share);

public sealed record WrappedCohortsDto(
    IReadOnlyList<WrappedCohortDto> Cohorts,
    IReadOnlyList<WrappedMemberDto> Debuts,
    IReadOnlyList<WrappedMemberDto> OldGuard);

public sealed record WrappedBotDto(
    double BlindHours,
    int Outages,
    double LongestOutageMinutes,
    int Questions,
    double CostUsd,
    WrappedPersonValueDto? TopAsker);

// Rarity: "legendary" | "epic" | "rare". Title and Reason are final Polish text. Emote: the
// custom emote an award is about ("Patron pepeLaugh"), to show in place of Emoji.
public sealed record WrappedAwardDto(
    string Key, string Title, string Reason, string Rarity, string Emoji, WrappedMemberDto Member, WrappedEmoteDto? Emote = null);

// ---- Stories ----

public sealed record WrappedServerDto(
    WrappedPeriodDto Period,
    WrappedGuildDto Guild,
    IReadOnlyList<WrappedDirectoryEntryDto> Members,
    WrappedServerVolumeDto Volume,
    WrappedHistoryDto? History,
    WrappedMonthsDto? Months,
    WrappedRhythmDto? Rhythm,
    WrappedSessionDto? Session,
    IReadOnlyList<WrappedChannelStatDto> Channels,
    IReadOnlyList<WrappedPersonValueDto> TopAuthors,
    WrappedServerWordsDto? Words,
    WrappedLaughParliamentDto? Laughs,
    WrappedServerReactionsDto? Reactions,
    WrappedQuoteDto? Hit,
    IReadOnlyList<WrappedPairDto> Duos,
    WrappedRallyDto? Rally,
    WrappedPersonValueDto? Monologue,
    WrappedServerVoiceDto? Voice,
    WrappedServerGamesDto? Games,
    WrappedPersonValueDto? TopListener,
    WrappedServerMemesDto? Memes,
    WrappedMilestonesDto? Milestones,
    IReadOnlyList<WrappedRecordDto> Records,
    WrappedCohortsDto? Cohorts,
    WrappedBotDto? Bot,
    IReadOnlyList<WrappedAwardDto> Awards);

public sealed record WrappedPersonalDto(
    WrappedPeriodDto Period,
    WrappedGuildDto Guild,
    WrappedMemberDto Member,
    WrappedTenureDto Tenure,
    WrappedVolumeDto? Volume,
    WrappedHistoryDto? History,
    WrappedMonthsDto? Months,
    WrappedRhythmDto? Rhythm,
    WrappedStreakDto? Streak,
    IReadOnlyList<WrappedChannelStatDto> Channels,
    WrappedWordsDto? Words,
    WrappedLaughDto? Laugh,
    WrappedDiacriticsDto? Diacritics,
    WrappedSwearsDto? Swears,
    WrappedStyleDto? Style,
    WrappedQuoteDto? MostYou,
    WrappedReactionsDto? Reactions,
    WrappedEmoteQuizDto? EmoteQuiz,
    WrappedQuoteDto? Hit,
    WrappedPeopleDto? People,
    WrappedConversationsDto? Conversations,
    WrappedVoiceDto? Voice,
    WrappedGamesDto? Games,
    WrappedListeningDto? Listening,
    WrappedDevicesDto? Devices,
    WrappedMemesDto? Memes,
    WrappedQuirksDto Quirks,
    WrappedMilestonesDto? Milestones,
    IReadOnlyList<WrappedRecordDto> Records,
    WrappedAwardDto? Award);
