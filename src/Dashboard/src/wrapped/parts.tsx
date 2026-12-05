// The small building blocks every slide is made of. Styling lives in wrapped.css.
import { useEffect, useRef, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { emojiUrl, userAvatarUrl } from '../ui/cdn'
import { initials } from '../ui/format'
import { channelLabel } from './deckShared'
import { flattering, nf, utcDay, wideGroups } from './format'
import { useStory } from './story'
import type { WrappedChannelStat, WrappedEmote, WrappedMember, WrappedQuote } from './types'

function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

export function Kicker({ children }: { children: ReactNode }) {
  return <div className="wr-kicker">{children}</div>
}

// Counts up from zero by rewriting the text node, so a number ticking costs no React render.
// Small numbers do not count, they just stand there; reduced motion gets the final value at once.
export function CountUp({ value, format = nf, ms = 900, wide = false }: { value: number; format?: (n: number) => string; ms?: number; wide?: boolean }) {
  const ref = useRef<HTMLSpanElement>(null)
  const { reduced } = useStory()

  useEffect(() => {
    const node = ref.current?.firstChild
    if (!node || reduced || value < 20) return
    const text = (n: number) => (wide ? wideGroups(format(n)) : format(n))
    let frame = 0
    const start = performance.now()
    const tick = (now: number) => {
      const progress = Math.min(1, (now - start) / ms)
      const eased = 1 - (1 - progress) ** 3
      node.nodeValue = text(Math.round(value * eased))
      if (progress < 1) frame = requestAnimationFrame(tick)
    }
    frame = requestAnimationFrame(tick)
    return () => {
      cancelAnimationFrame(frame)
      node.nodeValue = text(value)
    }
  }, [value, format, ms, reduced, wide])

  return <span ref={ref}>{wide ? wideGroups(format(value)) : format(value)}</span>
}

// The hero of a slide. The size class follows the length, so "7" and "1 234 567" both fill the
// width; a unit ("h") rides along at less than half the size.
export function Big({ value, text, unit, format = nf }: { value?: number; text?: string; unit?: string; format?: (n: number) => string }) {
  const shown = wideGroups(text ?? format(value ?? 0))
  const length = shown.length + (unit ? 0.5 + unit.length * 0.5 : 0)
  const size = length <= 3 ? ' is-xl' : length <= 6 ? '' : length <= 8 ? ' is-md' : length <= 11 ? ' is-sm' : ' is-xs'
  return (
    <div className={`wr-big${size}`}>
      {text === undefined && value !== undefined ? <CountUp value={value} format={format} wide /> : shown}
      {unit !== undefined && <small>{unit}</small>}
    </div>
  )
}

export interface Fact {
  value: ReactNode
  label: ReactNode
}

// A grid of small facts under a rule. Falsy entries are dropped, so a caller can write
// `condition && { ... }` for every optional fact; nothing renders when none is left.
export function Facts({ items, max = 6, three = false }: { items: (Fact | null | false | undefined)[]; max?: number; three?: boolean }) {
  const shown = items.filter((item): item is Fact => Boolean(item)).slice(0, max)
  if (shown.length === 0) return null
  return (
    <div className={`wr-facts${three ? ' is-3' : ''}`}>
      {shown.map((fact, i) => (
        <div key={i}>
          <b className={isWordy(fact.value) ? 'is-text' : undefined}>{fact.value}</b>
          <span>{fact.label}</span>
        </div>
      ))}
    </div>
  )
}

// A name, a channel or a weekday may wrap to a second line; a number never breaks.
function isWordy(value: ReactNode): boolean {
  return typeof value === 'string' && /\p{L}{4,}/u.test(value)
}

export interface RowItem {
  key: string
  label: ReactNode
  lead?: ReactNode
  value: number
  text?: string
  accent?: boolean
}

// Horizontal bars, the longest one full width.
export function Rows({ items, max }: { items: RowItem[]; max?: number }) {
  if (items.length === 0) return null
  const top = max ?? Math.max(...items.map((item) => item.value), 1e-9)
  return (
    <div className="wr-rows">
      {items.map((item, i) => (
        <div key={item.key} className={`wr-row${item.lead ? ' has-lead' : ''}${item.accent ? ' is-accent' : ''}`}>
          {item.lead && <span className="wr-row-lead">{item.lead}</span>}
          <span className="wr-row-label">{item.label}</span>
          <em>{item.text ?? nf(item.value)}</em>
          <div className="wr-bar">
            <i style={{ width: `${Math.max(3, (item.value / top) * 100)}%`, ...vars({ '--i': i }) }} />
          </div>
        </div>
      ))}
    </div>
  )
}

export function Av({ member, size }: { member: WrappedMember; size?: string }) {
  const [failed, setFailed] = useState(false)
  const url = userAvatarUrl(member.id, member.avatarHash, 128)
  return (
    <span className="wr-avatar" style={size ? vars({ '--s': size }) : undefined} title={member.name}>
      {url !== null && !failed ? (
        <img src={url} alt="" draggable={false} onError={() => setFailed(true)} />
      ) : (
        <b>{initials(member.name) || '?'}</b>
      )}
    </span>
  )
}

export function Avatars({ members, max = 6, size }: { members: WrappedMember[]; max?: number; size?: string }) {
  if (members.length === 0) return null
  const shown = members.slice(0, max)
  return (
    <div className="wr-avatars" style={size ? vars({ '--s': size }) : undefined}>
      {shown.map((member) => (
        <Av key={member.id} member={member} />
      ))}
      {members.length > shown.length && <small>+{members.length - shown.length}</small>}
    </div>
  )
}

export function Person({ member, size }: { member: WrappedMember; size?: string }) {
  return (
    <span className="wr-person">
      <Av member={member} size={size} />
      <span>{member.name}</span>
    </span>
  )
}

// A custom emote is an image from the CDN (":name:", or the fallback, when it is gone), a Unicode
// one is itself.
export function Emote({ emote, size, fallback }: { emote: WrappedEmote; size?: string; fallback?: ReactNode }) {
  const [failed, setFailed] = useState(false)
  const url = emojiUrl(emote.id, emote.isAnimated)
  return (
    <span className="wr-emote" style={size ? vars({ '--s': size }) : undefined} title={emote.id ? `:${emote.name}:` : emote.name}>
      {url === null ? (
        <span>{emote.name}</span>
      ) : failed ? (
        (fallback ?? <code>:{emote.name}:</code>)
      ) : (
        <img src={url} alt={`:${emote.name}:`} draggable={false} onError={() => setFailed(true)} />
      )}
    </span>
  )
}

export function Chip({ children, tone }: { children: ReactNode; tone?: 'solid' | 'accent' }) {
  return <span className={`wr-chip${tone ? ` is-${tone}` : ''}`}>{children}</span>
}

// A rank is shown only when it flatters: the podium or the top quarter.
export function RankChip({ rank, of, suffix = '' }: { rank: number; of: number; suffix?: string }) {
  if (!flattering(rank, of)) return null
  return (
    <Chip tone="solid">
      {rank}. miejsce na {of}
      {suffix}
    </Chip>
  )
}

// "Counted since February": the bot was blind before, and says so in the same corner every time.
export function Since({ text }: { text: string | null }) {
  if (text === null) return null
  return <div className="wr-since">{text}</div>
}

export function NewBadge() {
  return <span className="wr-new">nowy rekord</span>
}

// The text of a message with its custom emotes drawn where their ":name:" stands. One that is
// gone from Discord falls back to the name, as everywhere.
function withEmotes(text: string, emotes: WrappedEmote[]): ReactNode {
  if (emotes.length === 0) return text
  const byName = new Map(emotes.map((emote) => [`:${emote.name}:`, emote]))
  return text.split(/(:\w+:)/).map((part, index) => {
    const emote = byName.get(part)
    return emote ? <Emote key={index} emote={emote} size="1.3em" /> : part
  })
}

export interface QuoteCardProps {
  quote: WrappedQuote
  guildId: string
  variant?: 'big' | 'compact'
  /** Dates of an all-time story need their year. */
  withYear?: boolean
  /** The story's channel list: it tells the chat of a voice channel ("🔊 Ogólny") from a text channel. */
  channels?: WrappedChannelStat[]
}

// A message as a Discord-ish bubble: who, when, where, what, and how the server reacted.
// A hit is often a meme with no words at all, so the picture alone has to carry the card;
// the compact card keeps it as a thumbnail on the left.
export function QuoteCard({ quote, guildId, variant, withYear = false, channels }: QuoteCardProps) {
  const [imageFailed, setImageFailed] = useState(false)
  const text = quote.content.trim()
  const hasImage = quote.memeAttachmentId !== null && !imageFailed
  const thumb = hasImage && variant === 'compact'
  const jump = `https://discord.com/channels/${guildId}/${quote.channelId}/${quote.messageId}`
  const isVoice = channels?.some((channel) => channel.isVoice && channel.id === quote.channelId) ?? false

  const head = (
    <div className="wr-quote-head">
      <Av member={quote.author} size="1.9em" />
      <span>{quote.author.name}</span>
      <small>
        {utcDay(quote.createdAtUtc, withYear)} · {channelLabel({ name: quote.channelName, isVoice })}
      </small>
    </div>
  )
  const words =
    text !== '' ? (
      <blockquote className="wr-quote-text">{withEmotes(text, quote.emotes)}</blockquote>
    ) : hasImage ? null : (
      <div className="wr-quote-text">{quote.hasAttachments ? '📎 obrazek bez słów' : '…'}</div>
    )
  const image = hasImage && (
    <div className="wr-quote-img">
      <img src={`/api/stats/memes/thumbnails/${quote.memeAttachmentId}`} alt="" draggable={false} onError={() => setImageFailed(true)} />
    </div>
  )
  const foot = (
    <div className="wr-quote-foot">
      {quote.reactions.slice(0, 5).map((reaction) => (
        <span key={reaction.emote.id ?? reaction.emote.name} className="wr-react">
          <Emote emote={reaction.emote} />
          {reaction.count}
        </span>
      ))}
      <a href={jump} target="_blank" rel="noreferrer">
        otwórz ↗
      </a>
    </div>
  )

  if (thumb) {
    return (
      <figure className="wr-quote is-compact has-thumb">
        {image}
        <div className="wr-quote-body">
          {head}
          {words}
          {foot}
        </div>
      </figure>
    )
  }
  const classes = ['wr-quote', variant ? `is-${variant}` : '', hasImage ? (text === '' ? 'is-picture' : 'has-image') : ''].filter(Boolean).join(' ')
  return (
    <figure className={classes}>
      {head}
      {words}
      {image}
      {foot}
    </figure>
  )
}

// The meme itself, as large as the slide allows. The thumbnail route answers 404 or 503 in
// normal use, so a failed image becomes a line of text in a small box instead of a broken icon
// in a big empty one.
export function MemeImage({ attachmentId }: { attachmentId: string }) {
  const [failed, setFailed] = useState(false)
  return (
    <div className={`wr-meme${failed ? ' is-failed' : ''}`}>
      {failed ? (
        <span>obrazek został na Discordzie</span>
      ) : (
        <img src={`/api/stats/memes/thumbnails/${attachmentId}`} alt="" draggable={false} onError={() => setFailed(true)} />
      )}
    </div>
  )
}

export function Typing({ text = 'Wojtuś pisze' }: { text?: string }) {
  return (
    <div className="wr-typing">
      <i>
        <u />
        <u />
        <u />
      </i>
      {text}
    </div>
  )
}
