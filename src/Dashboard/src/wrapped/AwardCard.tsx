import { useRef, useState } from 'react'
import type { KeyboardEvent, PointerEvent, ReactNode } from 'react'
import { RARITY } from './copy'
import { Av, Emote } from './parts'
import type { WrappedAward } from './types'

export interface CardStat {
  value: string
  label: string
}

export interface AwardCardProps {
  award: WrappedAward
  /** "edycja 2026" / "kronika". */
  edition: string
  /** "nr 3/24": the place in the order of joining, not of activity. */
  serial: string | null
  stats: CardStat[]
  /** The back of the card. */
  back: ReactNode
}

// The finale: the whole story folded into one collectible card. The foil follows the pointer,
// a tap flips the card. The rarity changes the finish, never the quality of the layout.
export function AwardCard({ award, edition, serial, stats, back }: AwardCardProps) {
  const [flipped, setFlipped] = useState(false)
  const card = useRef<HTMLDivElement>(null)

  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const element = card.current
    if (element === null) return
    const rect = element.getBoundingClientRect()
    element.style.setProperty('--mx', ((event.clientX - rect.left) / rect.width).toFixed(3))
    element.style.setProperty('--my', ((event.clientY - rect.top) / rect.height).toFixed(3))
  }

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== 'Enter' && event.key !== ' ') return
    event.preventDefault()
    event.stopPropagation()
    setFlipped((f) => !f)
  }

  return (
    <div className="wr-cardwrap">
      <div
        ref={card}
        className={`wr-card is-${award.rarity}${flipped ? ' is-flipped' : ''}`}
        role="button"
        tabIndex={0}
        aria-pressed={flipped}
        aria-label={`Karta: ${award.title}. Stuknij, żeby odwrócić.`}
        data-wr-stop
        onClick={() => setFlipped((f) => !f)}
        onKeyDown={onKeyDown}
        onPointerMove={onPointerMove}
      >
        <div className="wr-card-face">
          <div className="wr-card-foil" />
          <div className="wr-card-top">
            <span>Wojtuś Wrapped</span>
            <b>{RARITY[award.rarity]}</b>
          </div>
          <div className="wr-card-hero">
            <Av member={award.member} />
            <em>{award.emote ? <Emote emote={award.emote} fallback={award.emoji} /> : award.emoji}</em>
          </div>
          <div className="wr-card-name">{award.member.name}</div>
          <div className={`wr-card-title${award.title.length > 20 ? ' is-long' : ''}`}>{award.title}</div>
          <div className="wr-card-reason">{award.reason}</div>
          {stats.length > 0 && (
            <div className="wr-card-stats">
              {stats.slice(0, 3).map((stat) => (
                <div key={stat.label}>
                  <b>{stat.value}</b>
                  <span>{stat.label}</span>
                </div>
              ))}
            </div>
          )}
          <div className="wr-card-serial">
            <span>{edition}</span>
            {serial !== null && <span>{serial}</span>}
          </div>
        </div>
        <div className="wr-card-face is-back">
          <div className="wr-card-foil" />
          {back}
          <div className="wr-grow" />
          <div className="wr-card-serial">
            <span>nie do wymiany. no dobra, do wymiany.</span>
          </div>
        </div>
      </div>
    </div>
  )
}
