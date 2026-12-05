// What both decks share: the slide factory and the few phrases that depend on the period.
import type { ReactNode } from 'react'
import { MONTHS_GEN, count, dec, parseLocal, pct, toLocalStamp, utcDay } from './format'
import { N } from './plural'
import type { Act, SlideSpec, Theme } from './story'
import type { WrappedChannelStat, WrappedPeriod } from './types'

export function spec(id: string, act: Act, theme: Theme, seconds: number, node: ReactNode): SlideSpec {
  return { id, act, theme, seconds, node }
}

/** Slides in order, the skipped ones (null) dropped. */
export function compact(slides: (SlideSpec | null | false | undefined)[]): SlideSpec[] {
  return slides.filter((slide): slide is SlideSpec => Boolean(slide))
}

/** "#general", or "🔊 Ogólny" for the text chat of a voice channel: Discord writes those without a hash. */
export function channelLabel(channel: { name: string; isVoice: boolean }): string {
  return channel.isVoice ? `🔊\u00a0${channel.name}` : `#${channel.name}`
}

/** The same where only the name of a channel is known: the voice chats are looked up in the story's own channel list. */
export function channelByName(name: string, channels: WrappedChannelStat[]): string {
  return channelLabel({ name, isVoice: channels.some((channel) => channel.isVoice && channel.name === name) })
}

/** "2026" / "od początku". */
export function periodName(period: WrappedPeriod): string {
  return period.year === null ? 'od początku' : String(period.year)
}

/** "w 2026" / "od początku": for sentences. */
export function inPeriod(period: WrappedPeriod): string {
  return period.year === null ? 'od początku' : `w ${period.year}`
}

/** "roku" / "wszech czasów": the second half of "Hit roku", for a title that holds in both views. */
export function era(d: { period: WrappedPeriod }): string {
  return d.period.year === null ? 'wszech czasów' : 'roku'
}

/** "stan na 5 grudnia" while the year is still running. */
export function asOf(period: WrappedPeriod): string | null {
  if (period.isComplete || period.year === null) return null
  return `stan na ${utcDay(period.toUtc)}`
}

// The bot started to see voice and presence later than text. When that start falls inside the
// period, the slide says so: "liczone od lutego".
export function sinceNote(period: WrappedPeriod, trackedFromUtc: string | null): string | null {
  if (trackedFromUtc === null) return null
  const tracked = new Date(trackedFromUtc).getTime()
  if (!(tracked > new Date(period.fromUtc).getTime() && tracked < new Date(period.toUtc).getTime())) return null
  const parts = parseLocal(toLocalStamp(trackedFromUtc))
  if (parts === null) return null
  return period.year === null ? `liczone od ${MONTHS_GEN[parts.month - 1]} ${parts.year}` : `liczone od ${MONTHS_GEN[parts.month - 1]}`
}

/** "↑ 12% r/r": growth worth a chip. A drop is never shown. */
export function growth(now: number, before: number | null): string | null {
  if (before === null || before <= 0) return null
  const change = (now - before) / before
  if (change < 0.05) return null
  return change >= 2 ? `↑ ${dec(now / before)}× r/r` : `↑ ${pct(change)} r/r`
}

const PAN_TADEUSZ_WORDS = 68_000

/** Words measured in copies of "Pan Tadeusz". */
export function tadeusz(words: number, server: boolean): string {
  const said = count(words, N.word)
  if (words >= PAN_TADEUSZ_WORDS) {
    return `${said}. To ${dec(words / PAN_TADEUSZ_WORDS)}× „Pan Tadeusz”, tylko z większą liczbą „xd”.`
  }
  if (words >= 3000) {
    return `${said}. To ${pct(words / PAN_TADEUSZ_WORDS)} „Pana Tadeusza”. Mickiewicz czuje oddech na plecach.`
  }
  if (server) return words === 0 ? 'Ani jednego słowa. Same obrazki.' : `${said}. Krótko i na temat.`
  // A handful of words is no "style" yet: the joke about not wasting them starts where there are some to waste.
  if (words === 0) return 'Ani jednego słowa. Obrazek mówi więcej.'
  if (words < 100) return `${said}. Każde na wagę złota.`
  return `${said}. Mało słów, zero lania wody. Szanuję.`
}

/** "2 h 30 min" / "45 min" from hours with one decimal. */
export function hoursAsDuration(hoursValue: number): number {
  return Math.round(hoursValue * 60)
}
