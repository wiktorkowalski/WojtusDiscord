// Wojtuś Wrapped API contract: mirrors src/DiscordEventService/Dtos/WrappedDtos.cs field for field.
// Snowflakes (ulong) arrive as strings, instants as ISO UTC. "*Local" strings are guild-local
// wall clock values: "yyyy-MM-ddTHH:mm" for an instant, "yyyy-MM-dd" for a day.
// A null section (or an empty list) means "not enough data": its slide is skipped.

// ---- Shared ----

export interface WrappedGuild {
  id: string
  name: string
  iconHash: string | null
}

export interface WrappedMember {
  id: string
  name: string
  avatarHash: string | null
}

export interface WrappedPeriod {
  key: string
  year: number | null
  fromUtc: string
  toUtc: string
  isComplete: boolean
  voiceTrackedFromUtc: string | null
  presenceTrackedFromUtc: string | null
}

export interface WrappedYear {
  year: number
  messages: number
  authors: number
  isComplete: boolean
}

// What the viewer of this very answer may open. openToMembers: the premiere is behind us.
// seesEveryone: the viewer may open anybody's personal story (an admin's preview).
// ownerOnly: nobody but its owner can open a personal story, so a slide may promise that.
export interface WrappedAccess {
  openToMembers: boolean
  seesEveryone: boolean
  ownerOnly: boolean
}

export interface WrappedIndex {
  guild: WrappedGuild
  years: WrappedYear[]
  defaultPeriod: string
  generatedAtUtc: string
  access: WrappedAccess
}

// id null = a Unicode emoji, and name is the character itself.
export interface WrappedEmote {
  name: string
  id: string | null
  isAnimated: boolean
}

export interface WrappedEmoteCount {
  emote: WrappedEmote
  count: number
}

export interface WrappedLabelCount {
  label: string
  value: number
}

export interface WrappedPersonValue {
  member: WrappedMember
  value: number
}

export interface WrappedQuote {
  messageId: string
  channelId: string
  channelName: string
  author: WrappedMember
  createdAtUtc: string
  content: string
  hasAttachments: boolean
  memeAttachmentId: string | null
  reactors: number
  reactions: WrappedEmoteCount[]
  /** The custom emotes the content names as ":name:". */
  emotes: WrappedEmote[]
}

export interface WrappedDirectoryEntry {
  member: WrappedMember
  messages: number
  voiceHours: number
  awardTitle: string | null
}

// ---- Volume, history, calendar ----

export interface WrappedVolume {
  messages: number
  rank: number
  authors: number
  shareOfServer: number
  words: number
  characters: number
  activeDays: number
  replies: number
  attachments: number
  links: number
  questions: number
  previousMessages: number | null
}

export interface WrappedServerVolume {
  messages: number
  authors: number
  words: number
  activeDays: number
  channels: number
  reactions: number
  voiceHours: number
  previousMessages: number | null
  previousAuthors: number | null
}

export type WrappedVerdict = 'record' | 'bestSince' | 'debut' | 'peak' | 'steady'
export type WrappedEpoch = 'origins' | 'drought' | 'golden' | 'revival' | 'hangover' | 'era'

export interface WrappedHistoryYear {
  year: number
  messages: number
  serverMessages: number
  authors: number
  label: WrappedEpoch | null
  topAuthor: WrappedMember | null
  topChannel: string | null
  topEmote: WrappedEmote | null
  nightShare: number
}

export interface WrappedHistory {
  years: WrappedHistoryYear[]
  verdict: WrappedVerdict
  verdictYear: number | null
  allTimeMessages: number
  allTimeRank: number
}

export interface WrappedMonths {
  counts: number[]
  serverCounts: number[]
  bestMonth: number | null
  bestMonthShare: number
  busiestDayLocal: string | null
  busiestDayCount: number
}

export type WrappedRhythmLabel = 'work' | 'night' | 'weekend' | 'evening' | 'everywhere'

export interface WrappedRhythm {
  heatmap: number[]
  peakHour: number
  peakWeekday: number
  label: WrappedRhythmLabel
  labelShare: number
  labelLift: number
  nightShare: number
  workShare: number
  meanHour: number
  latestNightLocal: string | null
}

export interface WrappedStreak {
  longestStreakDays: number
  streakStartLocal: string | null
  streakEndLocal: string | null
  activeDays: number
  activeWeeks: number
  weeks: number
  comebackGapDays: number | null
  comebackLocal: string | null
}

export interface WrappedChannelStat {
  id: string
  name: string
  /** The text chat of a voice channel, which Discord does not write with a "#". */
  isVoice: boolean
  messages: number
  share: number
  shareOfChannel: number
}

export interface WrappedTenure {
  firstMessageUtc: string | null
  joinedAtUtc: string | null
  accountCreatedUtc: string
  tenureRank: number
  tenureOf: number
  cohortYear: number
  cohort: WrappedMember[]
  firstMessage: WrappedQuote | null
}

// ---- Text ----

export interface WrappedSignatureWord {
  word: string
  count: number
  multiplier: number
  onlyYou: boolean
}

export interface WrappedWords {
  scope: 'year' | 'all'
  signature: WrappedSignatureWord[]
  vocabulary: number
  opener: string | null
  openerShare: number
  echo: string | null
  echoCount: number
}

export interface WrappedLaugh {
  faction: string
  laughMessages: number
  laughRate: number
  factions: WrappedLabelCount[]
  longestLaugh: string | null
  longestLaughLocal: string | null
}

export interface WrappedLaughSeats {
  faction: string
  messages: number
  seats: number
}

export interface WrappedLaughParliament {
  laughMessages: number
  factions: WrappedLaughSeats[]
  // label = the faction that won the year, value = the year.
  byYear: WrappedLabelCount[]
}

export type WrappedDiacriticsLabel = 'guardian' | 'sometimes' | 'rarely' | 'nokia'

export interface WrappedDiacritics {
  scope: 'year' | 'all'
  share: number
  withDiacritics: number
  without: number
  heroBare: string
  heroProper: string
  heroBareCount: number
  heroProperCount: number
  label: WrappedDiacriticsLabel
  serverShare: number
}

export interface WrappedSwears {
  total: number
  per100: number
  rank: number
  rankedAuthors: number
  roots: WrappedLabelCount[]
  distinctForms: number
  favouriteForm: string | null
  commaShare: number | null
  cleanRecord: boolean
}

export type WrappedArchetype = 'essayist' | 'machineGun' | 'telegraphist' | 'sniper' | 'narrator'
export type WrappedTrait = 'endDot' | 'ellipsis' | 'capsLock' | 'stretch' | 'noPunctuation' | 'exclamation'

export interface WrappedStyle {
  archetype: WrappedArchetype
  medianLength: number
  meanRun: number
  trait: WrappedTrait | null
  traitShare: number
  longestMessageLength: number
  longestMessageLocal: string | null
  monologueMessages: number
  monologueLocal: string | null
  stretchWord: string | null
  stretchLength: number
}

export interface WrappedServerWords {
  wordOfYear: string | null
  wordOfYearMessages: number
  wordOfYearAuthors: number
  /** Up to two words next in line; empty without a word of the year. */
  wordOfYearRunnersUp: string[]
  monthWords: (string | null)[]
  words: number
  swearsPer100: number
  greetings: WrappedLabelCount[]
}

// ---- Reactions ----

export interface WrappedReactions {
  given: number
  received: number
  distinctEmotes: number
  topGiven: WrappedEmoteCount[]
  topReceived: WrappedEmoteCount[]
  fan: WrappedPersonValue | null
  idol: WrappedPersonValue | null
  laughRate: number
  laughRank: number
  selfReactions: number
  medianReactionSeconds: number | null
  firstReactions: number
}

export interface WrappedEmoteQuiz {
  options: WrappedEmote[]
  answer: number
  answerCount: number
}

export interface WrappedServerReactions {
  total: number
  distinctEmotes: number
  topEmotes: WrappedEmoteCount[]
  topGivers: WrappedPersonValue[]
  topReceivers: WrappedPersonValue[]
  funniest: WrappedPersonValue | null
  fastestFinger: WrappedPersonValue | null
}

// ---- People ----

export type WrappedBondKind = 'chat' | 'replies' | 'reactions' | 'voice'

export interface WrappedBond {
  member: WrappedMember
  closeness: number
  bond: WrappedBondKind
  replies: number
  mentions: number
  chats: number
  reactionsGiven: number
  reactionsReceived: number
  voiceHours: number
}

export interface WrappedPeople {
  orbit: WrappedBond[]
  mutual: boolean
  secretFan: WrappedMember | null
  reach: number
  reachOf: number
}

export interface WrappedPair {
  first: WrappedMember
  second: WrappedMember
  strength: number
  replies: number
  reactions: number
  chats: number
  voiceHours: number
}

export interface WrappedRally {
  first: WrappedMember
  second: WrappedMember
  turns: number
  minutes: number
  channelName: string
  local: string
}

export interface WrappedConversations {
  started: number
  joined: number
  summoned: WrappedMember | null
  summonedRate: number
  lastWords: number
  rally: WrappedRally | null
  medianReplySeconds: number | null
  fastestResponder: WrappedPersonValue | null
}

export interface WrappedSession {
  startUtc: string
  endUtc: string
  messages: number
  // Everybody who wrote in it; `people` are the ones who wrote the most, by name.
  authors: number
  people: WrappedPersonValue[]
  topChannel: string
  words: string[]
  series: number[]
  hit: WrappedQuote | null
}

// ---- Voice ----

export interface WrappedSitting {
  startUtc: string
  endUtc: string
  hours: number
  with: WrappedMember[]
}

export interface WrappedVoice {
  hours: number
  rank: number
  rankOf: number
  days: number
  sittings: number
  longest: WrappedSitting | null
  favouriteChannel: string | null
  favouriteChannelHours: number
  partner: WrappedPersonValue | null
  partnerShare: number
  partnerMutual: boolean
  sharedHours: number
  aloneHours: number
  mutedShare: number
  deafenedShare: number
  streamingHours: number
  videoHours: number
  nightHours: number
  opened: number
  closed: number
  waitedMinutes: number
  longestWaitMinutes: number
  biggestGathering: number
  afkChannelHours: number
}

export interface WrappedVoiceLane {
  member: WrappedMember
  // [start, end, start, end, ...] in minutes from the night's startUtc.
  spans: number[]
}

export interface WrappedVoiceNight {
  startUtc: string
  endUtc: string
  personHours: number
  peak: number
  lanes: WrappedVoiceLane[]
}

export interface WrappedGathering {
  atUtc: string
  channelName: string
  // How many sat there at once; `people` are the ones of them a slide can name.
  size: number
  people: WrappedMember[]
}

export interface WrappedRitual {
  weekday: number
  hour: number
  hits: number
  weeks: number
  regulars: WrappedMember[]
}

export interface WrappedServerVoice {
  personHours: number
  people: number
  topPeople: WrappedPersonValue[]
  topChannels: WrappedLabelCount[]
  biggestGathering: WrappedGathering | null
  longestSitting: WrappedPersonValue | null
  longestSittingDetails: WrappedSitting | null
  topPair: WrappedPair | null
  night: WrappedVoiceNight | null
  ritual: WrappedRitual | null
}

// ---- Games, music, devices ----

export interface WrappedGame {
  name: string
  hours: number
  activeHours: number
  days: number
  players: number
}

export type WrappedLoyalty = 'monogamy' | 'hopper' | 'collector'

export interface WrappedGames {
  activeHours: number
  totalHours: number
  games: number
  top: WrappedGame[]
  loyalty: WrappedLoyalty
  topShare: number
  afkGame: WrappedGame | null
  longestSessionGame: string | null
  longestSessionHours: number
  lateNightGame: string | null
  lateNightLocal: string | null
  lateNights: number
  coPlayer: WrappedPersonValue | null
  coPlayGame: string | null
  playedOnce: string[]
}

export interface WrappedSquad {
  game: string
  atUtc: string
  // How many played at once; `players` are the ones of them a slide can name.
  size: number
  players: WrappedMember[]
}

export interface WrappedServerGames {
  activeHours: number
  games: number
  players: number
  top: WrappedGame[]
  squad: WrappedSquad | null
  topPlayer: WrappedPersonValue | null
}

export interface WrappedListening {
  hours: number
  days: number
  sessions: number
  longestHours: number
  estimatedTracks: number | null
  rank: number
  rankOf: number
}

export type WrappedDeviceLabel = 'phone' | 'desktop' | 'both' | 'browser'

export interface WrappedDevices {
  onlineHours: number
  desktopShare: number
  mobileShare: number
  webShare: number
  label: WrappedDeviceLabel
}

// ---- Memes ----

export interface WrappedMemes {
  posted: number
  rank: number
  rankOf: number
  reactionsReceived: number
  top: WrappedQuote | null
  templates: WrappedLabelCount[]
  tags: WrappedLabelCount[]
  franchise: string | null
  reposts: number
}

export interface WrappedServerMemes {
  posted: number
  topPosters: WrappedPersonValue[]
  top: WrappedQuote | null
  templates: WrappedLabelCount[]
  tags: WrappedLabelCount[]
  franchises: WrappedLabelCount[]
  reposts: number
}

// ---- Odds and ends ----

export interface WrappedGhostTyping {
  attempts: number
  ghosts: number
  longestGhostSeconds: number
  recordSeconds: number | null
  recordContent: string | null
}

export interface WrappedQuirks {
  edits: number
  mostEditsOnOneMessage: number
  deleted: number
  typing: WrappedGhostTyping | null
  botQuestions: number
  botCostUsd: number
  nameChanges: number
  names: string[]
  mentionsGiven: number
  mentionsReceived: number
  mostMentioned: WrappedPersonValue | null
  pollVotes: number
  topDomain: string | null
  topDomainCount: number
  capsMessages: number
  oldReactions: number
  oldestReactionYear: number | null
  emotesInText: number
}

export interface WrappedMilestone {
  number: number
  atUtc: string
  author: WrappedMember
  quote: WrappedQuote | null
}

export interface WrappedMilestones {
  reached: WrappedMilestone[]
  total: number
  next: number
  nextEstimateUtc: string | null
}

export type WrappedRecordKind = 'hour' | 'day' | 'turnout' | 'streak' | 'reactors' | 'season' | 'flood'

export interface WrappedRecord {
  kind: WrappedRecordKind
  value: number
  local: string | null
  member: WrappedMember | null
  isNew: boolean
  bestInPeriod: number | null
}

export interface WrappedCohort {
  year: number
  size: number
  active: number
  share: number
}

export interface WrappedCohorts {
  cohorts: WrappedCohort[]
  debuts: WrappedMember[]
  oldGuard: WrappedMember[]
}

export interface WrappedBot {
  blindHours: number
  outages: number
  longestOutageMinutes: number
  questions: number
  costUsd: number
  topAsker: WrappedPersonValue | null
}

// 'common' is no award: the ticket of a member who was around too little for a title.
export type WrappedRarity = 'legendary' | 'epic' | 'rare' | 'common'

export interface WrappedAward {
  key: string
  title: string
  reason: string
  rarity: WrappedRarity
  emoji: string
  member: WrappedMember
  /** The custom emote the award is about; shown in place of the emoji. */
  emote: WrappedEmote | null
}

// ---- Stories ----

export interface WrappedServer {
  period: WrappedPeriod
  guild: WrappedGuild
  members: WrappedDirectoryEntry[]
  volume: WrappedServerVolume
  history: WrappedHistory | null
  months: WrappedMonths | null
  rhythm: WrappedRhythm | null
  session: WrappedSession | null
  channels: WrappedChannelStat[]
  topAuthors: WrappedPersonValue[]
  words: WrappedServerWords | null
  laughs: WrappedLaughParliament | null
  reactions: WrappedServerReactions | null
  hit: WrappedQuote | null
  duos: WrappedPair[]
  rally: WrappedRally | null
  monologue: WrappedPersonValue | null
  voice: WrappedServerVoice | null
  games: WrappedServerGames | null
  topListener: WrappedPersonValue | null
  memes: WrappedServerMemes | null
  milestones: WrappedMilestones | null
  records: WrappedRecord[]
  cohorts: WrappedCohorts | null
  bot: WrappedBot | null
  awards: WrappedAward[]
}

export interface WrappedPersonal {
  period: WrappedPeriod
  guild: WrappedGuild
  member: WrappedMember
  tenure: WrappedTenure
  volume: WrappedVolume | null
  history: WrappedHistory | null
  months: WrappedMonths | null
  rhythm: WrappedRhythm | null
  streak: WrappedStreak | null
  channels: WrappedChannelStat[]
  words: WrappedWords | null
  laugh: WrappedLaugh | null
  diacritics: WrappedDiacritics | null
  swears: WrappedSwears | null
  style: WrappedStyle | null
  mostYou: WrappedQuote | null
  reactions: WrappedReactions | null
  emoteQuiz: WrappedEmoteQuiz | null
  hit: WrappedQuote | null
  people: WrappedPeople | null
  conversations: WrappedConversations | null
  voice: WrappedVoice | null
  games: WrappedGames | null
  listening: WrappedListening | null
  devices: WrappedDevices | null
  memes: WrappedMemes | null
  quirks: WrappedQuirks
  milestones: WrappedMilestones | null
  records: WrappedRecord[]
  award: WrappedAward | null
}
