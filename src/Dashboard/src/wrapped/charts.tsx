// The bigger visuals: columns, heatmap, orbit, hemicycle, lanes, seismograph, timeline.
import { Fragment } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { BOND, EPOCH, FACTION_COLOR, factionName } from './copy'
import { WEEKDAYS_SHORT, minutesBetween, nf, pct, utcTime } from './format'
import { Av, Avatars, Emote } from './parts'
import type {
  WrappedBond,
  WrappedHistoryYear,
  WrappedLabelCount,
  WrappedLaughSeats,
  WrappedMember,
  WrappedPair,
  WrappedVoiceLane,
} from './types'

function vars(values: Record<string, string | number>): CSSProperties {
  return values as CSSProperties
}

export interface ColumnsProps {
  values: number[]
  labels: string[]
  /** A second series drawn as a dashed outline, scaled to its own maximum (the server behind you). */
  outline?: number[]
  peak?: number | null
  peakLabel?: string
  tall?: boolean
}

export function Columns({ values, labels, outline, peak = null, peakLabel, tall = false }: ColumnsProps) {
  const top = Math.max(...values, 1)
  const outlineTop = outline ? Math.max(...outline, 1) : 1
  return (
    <div className={`wr-colchart${tall ? ' is-tall' : ''}`}>
      <div className="wr-cols">
        {values.map((value, i) => {
          const height = (value / top) * 100
          return (
            <div key={i} className={`wr-col${i === peak ? ' is-peak' : ''}`}>
              {outline && <u style={{ height: `${(outline[i] / outlineTop) * 100}%` }} />}
              <i style={{ height: `${height}%`, ...vars({ '--i': i }) }} />
              {i === peak && peakLabel && <b style={{ bottom: `${height}%` }}>{peakLabel}</b>}
            </div>
          )
        })}
      </div>
      <div className="wr-collabels">
        {labels.map((label, i) => (
          <span key={i} className={i === peak ? 'is-peak' : ''}>
            {label}
          </span>
        ))}
      </div>
    </div>
  )
}

// 7 x 24, Monday first. Opacity carries the count; the single busiest cell takes the accent.
export function Heat({ cells }: { cells: number[] }) {
  const top = Math.max(...cells, 1)
  const peak = cells.indexOf(top)
  return (
    <div>
      <div className="wr-heat">
        {WEEKDAYS_SHORT.map((day, d) => (
          <Fragment key={day}>
            <span>{day}</span>
            {Array.from({ length: 24 }, (_, h) => {
              const index = d * 24 + h
              const value = cells[index] ?? 0
              const opacity = value === 0 ? 0.07 : 0.16 + 0.84 * (value / top) ** 0.6
              return <i key={h} className={index === peak ? 'is-peak' : undefined} style={{ opacity: Number(opacity.toFixed(2)) }} />
            })}
          </Fragment>
        ))}
      </div>
      <div className="wr-heat-axis">
        <span />
        <span>0:00</span>
        <span>6:00</span>
        <span>12:00</span>
        <span>18:00</span>
      </div>
    </div>
  )
}

// You in the middle, the people you talk to around you: the closer the bond, the closer the orbit.
export function Orbit({ me, bonds }: { me: WrappedMember; bonds: WrappedBond[] }) {
  const count = bonds.length
  return (
    <div className="wr-orbit">
      <u style={{ width: '50%' }} />
      <u style={{ width: '76%' }} />
      <u style={{ width: '100%' }} />
      <div className="wr-orbit-me" style={{ left: '50%', top: '50%' }}>
        <Av member={me} size="3.7em" />
      </div>
      {bonds.map((bond, i) => {
        const angle = ((-90 + (360 / count) * i) * Math.PI) / 180
        const radius = 26 + (1 - Math.max(0, Math.min(1, bond.closeness))) * 21
        const left = 50 + Math.cos(angle) * radius
        const top = 50 + Math.sin(angle) * radius
        return (
          <div key={bond.member.id} className="wr-orbit-node" style={{ left: `${left}%`, top: `${top}%`, ...vars({ '--i': i }) }}>
            <Av member={bond.member} size={`${(2.3 + bond.closeness * 0.9).toFixed(2)}em`} />
            <b>{bond.member.name}</b>
            <small>{BOND[bond.bond]}</small>
          </div>
        )
      })}
    </div>
  )
}

interface Seat {
  x: number
  y: number
  angle: number
  radius: number
}

// Seat positions of a hemicycle: rows of arcs, seats per row in proportion to the arc's length,
// ordered left to right the way a parliament chart hands them out.
function hemicycle(total: number, rows: number): Seat[] {
  const inner = 0.4
  const radii = Array.from({ length: rows }, (_, i) => inner + ((1 - inner) * i) / (rows - 1))
  const sum = radii.reduce((a, b) => a + b, 0)
  const counts = radii.map((radius) => Math.floor((total * radius) / sum))
  let rest = total - counts.reduce((a, b) => a + b, 0)
  for (let row = rows - 1; rest > 0; row = (row - 1 + rows) % rows) {
    counts[row]++
    rest--
  }

  const seats: Seat[] = []
  radii.forEach((radius, row) => {
    const n = counts[row]
    for (let k = 0; k < n; k++) {
      const angle = n === 1 ? Math.PI / 2 : (Math.PI * k) / (n - 1)
      seats.push({ x: -Math.cos(angle) * radius, y: -Math.sin(angle) * radius, angle, radius })
    }
  })
  return seats.sort((a, b) => a.angle - b.angle || a.radius - b.radius)
}

const SEATS = 460
const SEAT_LAYOUT = hemicycle(SEATS, 11)

// The Sejm of laughter: 460 seats split between the ways the server laughs.
export function Parliament({ factions }: { factions: WrappedLaughSeats[] }) {
  const colors: string[] = []
  for (const faction of factions) {
    for (let i = 0; i < faction.seats && colors.length < SEATS; i++) colors.push(FACTION_COLOR[faction.faction] ?? '#8a84a3')
  }
  const total = factions.reduce((sum, faction) => sum + faction.messages, 0)

  return (
    <div className="wr-parl">
      <svg viewBox="-1.04 -1.04 2.08 1.08" role="img" aria-label="Podział mandatów między frakcje śmiechu">
        {SEAT_LAYOUT.map((seat, i) => (
          <circle key={i} cx={seat.x.toFixed(4)} cy={seat.y.toFixed(4)} r={0.021} fill={colors[i] ?? 'rgb(255 255 255 / 0.12)'} />
        ))}
      </svg>
      <div className="wr-legend">
        {factions.slice(0, 8).map((faction) => (
          <div key={faction.faction}>
            <i style={{ background: FACTION_COLOR[faction.faction] ?? '#8a84a3' }} />
            {factionName(faction.faction)}
            <em>
              {faction.seats} · {pct(total > 0 ? faction.messages / total : 0)}
            </em>
          </div>
        ))}
      </div>
    </div>
  )
}

// Which faction ruled which year, as one coloured strip.
export function FactionYears({ byYear }: { byYear: WrappedLabelCount[] }) {
  if (byYear.length < 2) return null
  return (
    <div className="wr-yearstrip">
      {byYear.map((entry) => (
        <div key={entry.value}>
          <i style={{ background: FACTION_COLOR[entry.label] ?? '#8a84a3' }} />
          <b>’{String(entry.value).slice(-2)}</b>
        </div>
      ))}
    </div>
  )
}

// One night on voice as lanes: who sat when, from the first join to the last leave.
export function Lanes({ startUtc, endUtc, lanes, max = 9 }: { startUtc: string; endUtc: string; lanes: WrappedVoiceLane[]; max?: number }) {
  const total = Math.max(1, minutesBetween(startUtc, endUtc))
  const shown = lanes.slice(0, max)
  const middle = new Date((new Date(startUtc).getTime() + new Date(endUtc).getTime()) / 2).toISOString()
  return (
    <div className="wr-lanechart">
      <div className="wr-lanes" style={vars({ '--n': shown.length })}>
        {shown.map((lane, row) => (
          <div key={lane.member.id} className="wr-lane">
            <span>
              <Av member={lane.member} />
              <b>{lane.member.name}</b>
            </span>
            <div>
              {Array.from({ length: Math.floor(lane.spans.length / 2) }, (_, k) => {
                const from = lane.spans[k * 2]
                const to = lane.spans[k * 2 + 1]
                return (
                  <i
                    key={k}
                    style={{ left: `${(from / total) * 100}%`, width: `${Math.max(0.5, ((to - from) / total) * 100)}%`, ...vars({ '--i': row }) }}
                  />
                )
              })}
            </div>
          </div>
        ))}
        <div className="wr-lane-axis">
          <span>{utcTime(startUtc)}</span>
          <span>{utcTime(middle)}</span>
          <span>{utcTime(endUtc)}</span>
        </div>
      </div>
    </div>
  )
}

// Messages per five minutes, mirrored around a centre line like a seismograph trace.
export function Seismograph({ series, startUtc, endUtc }: { series: number[]; startUtc: string; endUtc: string }) {
  const top = Math.max(...series, 1)
  const peak = series.indexOf(top)
  const count = Math.max(series.length, 1)
  return (
    <div className="wr-seismo">
      <svg viewBox={`0 0 ${count} 100`} preserveAspectRatio="none" role="img" aria-label="Wiadomości co pięć minut">
        <rect x="0" y="49.6" width={count} height="0.8" fill="currentColor" opacity="0.35" />
        {series.map((value, i) => {
          const half = 2 + (value / top) * 46
          return (
            <rect
              key={i}
              x={i + 0.18}
              y={50 - half}
              width={0.64}
              height={half * 2}
              fill={i === peak ? 'var(--accent)' : 'currentColor'}
              opacity={value === 0 ? 0.3 : 1}
            />
          )
        })}
      </svg>
      <div className="wr-seismo-axis">
        <span>{utcTime(startUtc)}</span>
        <span>{utcTime(endUtc)}</span>
      </div>
    </div>
  )
}

// The server year by year: a bar, the epoch's name, who and what ruled it.
export function Timeline({ years, current }: { years: WrappedHistoryYear[]; current: number | null }) {
  const top = Math.max(...years.map((y) => y.messages), 1)
  return (
    <div className="wr-timeline" style={vars({ '--n': years.length })}>
      {years.map((year, i) => {
        const epoch = year.label ? EPOCH[year.label] : ''
        return (
          <div key={year.year} className={`wr-epoch${year.year === current ? ' is-now' : ''}${year.label === 'golden' ? ' is-golden' : ''}`}>
            <b>’{String(year.year).slice(-2)}</b>
            <div>
              <i style={{ width: `${Math.max(1, (year.messages / top) * 52)}%`, ...vars({ '--i': i }) }} />
              <span>{nf(year.messages)}</span>
              {epoch !== '' && <em>{epoch}</em>}
            </div>
            <span>
              {year.topEmote && <Emote emote={year.topEmote} size="1.55em" />}
              {year.topAuthor && <Av member={year.topAuthor} />}
            </span>
          </div>
        )
      })}
    </div>
  )
}

export function Split({ parts, labels }: { parts: number[]; labels?: ReactNode[] }) {
  const sum = parts.reduce((a, b) => a + b, 0) || 1
  return (
    <div>
      <div className="wr-split">
        {parts.map((part, i) => (
          <i key={i} style={{ width: `${(part / sum) * 100}%` }} />
        ))}
      </div>
      {labels && (
        <div className="wr-split-legend" style={{ marginTop: '0.4em' }}>
          {labels.map((label, i) => (
            <span key={i}>{label}</span>
          ))}
        </div>
      )}
    </div>
  )
}

// A 0..1 gauge with an optional marker (where the server stands).
export function Gauge({ share, marker, left, right }: { share: number; marker?: number; left: string; right: string }) {
  return (
    <div>
      <div className="wr-gauge">
        <i style={{ width: `${Math.max(0, Math.min(1, share)) * 100}%` }} />
        {marker !== undefined && <u style={{ left: `${Math.max(0, Math.min(1, marker)) * 100}%` }} />}
      </div>
      <div className="wr-gauge-legend" style={{ marginTop: '0.5em' }}>
        <span>{left}</span>
        <span>{right}</span>
      </div>
    </div>
  )
}

export function Duo({ pair, note, index = 0 }: { pair: WrappedPair; note: string; index?: number }) {
  return (
    <div className="wr-duo">
      <Avatars members={[pair.first, pair.second]} size="2.5em" />
      <b>
        {pair.first.name} + {pair.second.name}
      </b>
      <span>{note}</span>
      <div className="wr-bar">
        <i style={{ width: `${Math.max(4, Math.min(1, pair.strength) * 100)}%`, ...vars({ '--i': index }) }} />
      </div>
    </div>
  )
}
