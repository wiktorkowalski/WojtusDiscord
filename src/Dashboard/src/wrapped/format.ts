// Numbers, dates and small deterministic helpers for the Wrapped slides. No React here.
import { plural } from './plural'
import type { Forms } from './plural'

const NNBSP = ' ' // narrow no-break space: the Polish thousands separator
const NBSP = ' '

/** 18432 -> "18 432" (also for four digits, which pl-PL leaves ungrouped). */
export function nf(n: number): string {
  const whole = Math.round(Math.abs(n)).toString()
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, NNBSP)
  return n < 0 ? `-${grouped}` : grouped
}

/** One decimal with a comma, dropped when it is zero: 12.5 -> "12,5", 3 -> "3". */
export function dec(n: number, digits = 1): string {
  const fixed = n.toFixed(digits)
  const [whole, frac] = fixed.split('.')
  const grouped = nf(Number(whole))
  return frac && Number(frac) !== 0 ? `${grouped},${frac}` : grouped
}

/** "214 tys." / "1,2 mln" for hero numbers that would not fit otherwise. */
export function compactPl(n: number): string {
  if (n >= 1_000_000) return `${dec(n / 1_000_000)}${NBSP}mln`
  if (n >= 100_000) return `${nf(Math.round(n / 1000))}${NBSP}tys.`
  return nf(n)
}

/** A 0..1 share as a percentage: "38%", "<1%" for something tiny but real. */
export function pct(share: number): string {
  const value = share * 100
  if (value > 0 && value < 1) return '<1%'
  return `${Math.round(value)}%`
}

/** The number of hours alone: one decimal under 100, whole above ("9,5", "312"). */
export function hoursValue(h: number): string {
  return h >= 100 ? nf(Math.round(h)) : dec(h)
}

/** Hours with their unit: "9,5 h", "312 h". */
export function hours(h: number): string {
  return `${hoursValue(h)}${NBSP}h`
}

/** For a hero number: the thin thousands gap all but disappears at display sizes, a full no-break space holds. */
export function wideGroups(text: string): string {
  return text.replaceAll(NNBSP, NBSP)
}

/** Minutes as "9 h 14 min" / "47 min". */
export function duration(minutes: number): string {
  const total = Math.max(0, Math.round(minutes))
  const h = Math.floor(total / 60)
  const m = total % 60
  if (h === 0) return `${m}${NBSP}min`
  return m === 0 ? `${h}${NBSP}h` : `${h}${NBSP}h ${m}${NBSP}min`
}

/** Seconds as "42 s" / "3 min 10 s" / "2 h 5 min". */
export function seconds(s: number): string {
  const total = Math.max(0, Math.round(s))
  if (total < 60) return `${total}${NBSP}s`
  if (total < 3600) {
    const rest = total % 60
    return rest === 0 ? `${Math.floor(total / 60)}${NBSP}min` : `${Math.floor(total / 60)}${NBSP}min ${rest}${NBSP}s`
  }
  return duration(total / 60)
}

/** "5 wiadomości": the number and its noun in the right form. */
export function count(n: number, forms: Forms): string {
  return `${nf(n)}${NBSP}${plural(n, forms)}`
}

/** "w 37 wiadomościach": the locative, which the three-form table does not hold. */
export function inMessages(n: number): string {
  return `w${NBSP}${nf(n)}${NBSP}${n === 1 ? 'wiadomości' : 'wiadomościach'}`
}

/** "od 3 osób": the genitive, which after a number has two forms only. */
export function fromPeople(n: number): string {
  return `od${NBSP}${nf(n)}${NBSP}${n === 1 ? 'osoby' : 'osób'}`
}

/** "z 44 tygodni": the genitive again, for "18 z 44 tygodni". */
export function ofWeeks(n: number): string {
  return `z${NBSP}${nf(n)}${NBSP}${n === 1 ? 'tygodnia' : 'tygodni'}`
}

export function usd(n: number): string {
  return `${n < 10 ? n.toFixed(2).replace('.', ',') : dec(n)}${NBSP}$`
}

export const MONTHS = ['styczeń', 'luty', 'marzec', 'kwiecień', 'maj', 'czerwiec', 'lipiec', 'sierpień', 'wrzesień', 'październik', 'listopad', 'grudzień'] as const
export const MONTHS_GEN = ['stycznia', 'lutego', 'marca', 'kwietnia', 'maja', 'czerwca', 'lipca', 'sierpnia', 'września', 'października', 'listopada', 'grudnia'] as const
export const MONTHS_SHORT = ['sty', 'lut', 'mar', 'kwi', 'maj', 'cze', 'lip', 'sie', 'wrz', 'paź', 'lis', 'gru'] as const
// Monday first, like the API.
export const WEEKDAYS = ['poniedziałek', 'wtorek', 'środa', 'czwartek', 'piątek', 'sobota', 'niedziela'] as const
export const WEEKDAYS_SHORT = ['pn', 'wt', 'śr', 'cz', 'pt', 'sb', 'nd'] as const
// "w poniedziałki", "we wtorki": the habit form.
export const WEEKDAYS_HABIT = ['w poniedziałki', 'we wtorki', 'w środy', 'w czwartki', 'w piątki', 'w soboty', 'w niedziele'] as const

interface LocalParts {
  year: number
  month: number // 1..12
  day: number
  hour: number | null
  minute: number | null
}

/** Parses a guild-local stamp ("2026-03-14" or "2026-03-14T23:05") without any time zone maths. */
export function parseLocal(stamp: string | null | undefined): LocalParts | null {
  if (!stamp) return null
  const m = /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2}))?/.exec(stamp)
  if (!m) return null
  return {
    year: Number(m[1]),
    month: Number(m[2]),
    day: Number(m[3]),
    hour: m[4] === undefined ? null : Number(m[4]),
    minute: m[5] === undefined ? null : Number(m[5]),
  }
}

/** "14 marca", with the year when asked ("14 marca 2019"). */
export function localDay(stamp: string | null | undefined, withYear = false): string {
  const p = parseLocal(stamp)
  if (!p) return stamp ?? ''
  const base = `${p.day}${NBSP}${MONTHS_GEN[p.month - 1]}`
  return withYear ? `${base} ${p.year}` : base
}

/** "04:37" out of a local stamp with a time. */
export function localTime(stamp: string | null | undefined): string {
  const p = parseLocal(stamp)
  if (!p || p.hour === null || p.minute === null) return ''
  return `${String(p.hour).padStart(2, '0')}:${String(p.minute).padStart(2, '0')}`
}

/** "14 marca, 04:37". */
export function localMoment(stamp: string | null | undefined, withYear = false): string {
  const time = localTime(stamp)
  return time ? `${localDay(stamp, withYear)}, ${time}` : localDay(stamp, withYear)
}

const ZONE = 'Europe/Warsaw'
const partsFormat = new Intl.DateTimeFormat('en-GB', {
  timeZone: ZONE,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
})

/** A UTC instant as the guild-local stamp "yyyy-MM-ddTHH:mm", so one set of formatters serves both. */
export function toLocalStamp(utc: string | null | undefined): string | null {
  if (!utc) return null
  const date = new Date(utc)
  if (Number.isNaN(date.getTime())) return null
  const parts: Record<string, string> = {}
  for (const part of partsFormat.formatToParts(date)) parts[part.type] = part.value
  return `${parts.year}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}`
}

export function utcDay(utc: string | null | undefined, withYear = false): string {
  return localDay(toLocalStamp(utc), withYear)
}

export function utcMoment(utc: string | null | undefined, withYear = false): string {
  return localMoment(toLocalStamp(utc), withYear)
}

export function utcTime(utc: string | null | undefined): string {
  return localTime(toLocalStamp(utc))
}

export function utcYear(utc: string | null | undefined): number | null {
  return parseLocal(toLocalStamp(utc))?.year ?? null
}

/** The year of the earlier of two instants, either of which can be missing. */
export function earlierYear(a: string | null, b: string | null): number | null {
  if (a === null || b === null) return utcYear(a ?? b)
  return utcYear(Date.parse(a) <= Date.parse(b) ? a : b)
}

/** "luty 2026" / "lutego" for the "counted since" notes. */
export function utcMonthGen(utc: string | null | undefined): string {
  const p = parseLocal(toLocalStamp(utc))
  return p ? MONTHS_GEN[p.month - 1] : ''
}

/** "marzec 2027": a forecast with a day would pretend to a precision it does not have. */
export function utcMonthYear(utc: string | null | undefined): string {
  const p = parseLocal(toLocalStamp(utc))
  return p ? `${MONTHS[p.month - 1]} ${p.year}` : ''
}

/** "21:00" from a whole hour; "21:30" from a fractional one. */
export function hourLabel(hour: number): string {
  const whole = Math.floor(hour)
  const minutes = Math.round((hour - whole) * 60)
  return `${String(whole % 24).padStart(2, '0')}:${String(minutes === 60 ? 0 : minutes).padStart(2, '0')}`
}

/** Minutes between two UTC instants. */
export function minutesBetween(fromUtc: string, toUtc: string): number {
  return (new Date(toUtc).getTime() - new Date(fromUtc).getTime()) / 60_000
}

/** A rank worth showing: the podium, or the top quarter of a ranking with some depth. */
export function flattering(rank: number, of: number): boolean {
  if (rank < 1) return false
  if (rank <= 3) return true
  return of >= 8 && rank <= Math.ceil(of / 4)
}

// ---- Deterministic randomness: the same story must look the same on every visit ----

/** FNV-1a, 32 bit. */
export function hash(text: string): number {
  let h = 0x811c9dc5
  for (let i = 0; i < text.length; i++) {
    h ^= text.charCodeAt(i)
    h = Math.imul(h, 0x01000193)
  }
  return h >>> 0
}

/** mulberry32: a tiny seeded generator. */
export function seeded(seed: number): () => number {
  let a = seed >>> 0
  return () => {
    a = (a + 0x6d2b79f5) >>> 0
    let t = a
    t = Math.imul(t ^ (t >>> 15), t | 1)
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61)
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

export function shuffled<T>(items: readonly T[], seed: string): T[] {
  const out = [...items]
  const random = seeded(hash(seed))
  for (let i = out.length - 1; i > 0; i--) {
    const j = Math.floor(random() * (i + 1))
    ;[out[i], out[j]] = [out[j], out[i]]
  }
  return out
}

/** One of the variants, stable for a seed: friends comparing screens see different jokes. */
export function pick<T>(variants: readonly T[], seed: string): T {
  return variants[hash(seed) % variants.length]
}

/** Cuts a long string at a word boundary and adds an ellipsis. */
export function clip(text: string, max: number): string {
  if (text.length <= max) return text
  const cut = text.slice(0, max - 1)
  const space = cut.lastIndexOf(' ')
  return `${(space > max * 0.6 ? cut.slice(0, space) : cut).trimEnd()}…`
}
