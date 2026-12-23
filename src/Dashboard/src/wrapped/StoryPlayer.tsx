import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, MouseEvent, PointerEvent } from 'react'
import { StoryContext, THEME_BG, useReducedMotion } from './story'
import type { SlideSpec, StoryValue, StoryView } from './story'

export interface StoryPlayerProps {
  slides: SlideSpec[]
  /** Short label in the frame's chrome, e.g. "wiktor · 2026". */
  label: string
  /** Deep link (?s=): start here and never move on by itself. */
  initialIndex?: number
  autoPlay: boolean
  onClose: () => void
  switchView: ((view: StoryView) => void) | null
}

const HOLD_MS = 220
const SWIPE_PX = 48
const MOVE_PX = 10

// A tap on something that has its own job (a quiz tile, a link, the card) is not navigation.
function isInteractive(target: EventTarget | null): boolean {
  return target instanceof Element && target.closest('a, button, select, input, textarea, [data-wr-stop]') !== null
}

function clamp(value: number, max: number): number {
  return Math.min(Math.max(0, max), Math.max(0, value))
}

// The story frame: progress segments, tap zones (left third = back), swipe, hold to pause,
// keyboard, and a timer that is nothing but the CSS animation of the current segment.
export function StoryPlayer({ slides, label, initialIndex = 0, autoPlay, onClose, switchView }: StoryPlayerProps) {
  const reduced = useReducedMotion()
  const last = slides.length - 1
  const [index, setIndex] = useState(() => clamp(initialIndex, last))
  const [userPaused, setUserPaused] = useState(false)
  const [held, setHeld] = useState(false)
  const [hidden, setHidden] = useState(false)
  const [answers, setAnswers] = useState<Readonly<Record<string, boolean>>>({})

  const press = useRef<{ x: number; y: number; timer: number } | null>(null)
  const suppressClick = useRef(false)

  const next = useCallback(() => setIndex((i) => Math.min(last, i + 1)), [last])
  const prev = useCallback(() => setIndex((i) => Math.max(0, i - 1)), [])
  const restart = useCallback(() => setIndex(0), [])
  const answer = useCallback((quizId: string, correct: boolean) => {
    setAnswers((current) => (quizId in current ? current : { ...current, [quizId]: correct }))
  }, [])

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const target = event.target
      if (target instanceof HTMLElement && ['SELECT', 'INPUT', 'TEXTAREA'].includes(target.tagName)) return
      switch (event.key) {
        case 'ArrowRight':
          next()
          break
        case 'ArrowLeft':
          prev()
          break
        case ' ':
          // On a focused button or link the space bar keeps its own meaning.
          if (target instanceof HTMLElement && ['BUTTON', 'A'].includes(target.tagName)) return
          event.preventDefault()
          setUserPaused((p) => !p)
          break
        case 'Home':
          setIndex(0)
          break
        case 'End':
          setIndex(last)
          break
        case 'Escape':
          onClose()
          break
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [next, prev, last, onClose])

  useEffect(() => {
    const onVisibility = () => setHidden(document.hidden)
    document.addEventListener('visibilitychange', onVisibility)
    return () => document.removeEventListener('visibilitychange', onVisibility)
  }, [])

  const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
    if (isInteractive(event.target)) return
    suppressClick.current = false
    const timer = window.setTimeout(() => setHeld(true), HOLD_MS)
    press.current = { x: event.clientX, y: event.clientY, timer }
  }

  // A finger that moves is a swipe, however slow: it must not turn into a hold.
  const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
    const start = press.current
    if (start === null || held) return
    if (Math.hypot(event.clientX - start.x, event.clientY - start.y) > MOVE_PX) window.clearTimeout(start.timer)
  }

  const endPress = (event: PointerEvent<HTMLDivElement>, cancelled: boolean) => {
    const start = press.current
    if (start === null) return
    press.current = null
    window.clearTimeout(start.timer)
    if (held) {
      // The finger that paused the story must not also turn the page.
      setHeld(false)
      suppressClick.current = true
      return
    }
    if (cancelled) return
    const dx = event.clientX - start.x
    const dy = event.clientY - start.y
    if (Math.abs(dx) > SWIPE_PX && Math.abs(dx) > Math.abs(dy) * 1.5) {
      suppressClick.current = true
      if (dx < 0) next()
      else prev()
    }
  }

  const onClick = (event: MouseEvent<HTMLDivElement>) => {
    if (suppressClick.current) {
      suppressClick.current = false
      return
    }
    if (isInteractive(event.target)) return
    const rect = event.currentTarget.getBoundingClientRect()
    if (event.clientX - rect.left < rect.width * 0.3) prev()
    else next()
  }

  const value = useMemo<StoryValue>(
    () => ({ reduced, paused: userPaused || held || hidden, answers, answer, restart, switchView }),
    [reduced, userPaused, held, hidden, answers, answer, restart, switchView],
  )

  if (slides.length === 0) return null

  const slide = slides[clamp(index, last)]
  const paused = userPaused || held || hidden
  const timed = autoPlay && !reduced && slide.seconds > 0

  return (
    <StoryContext.Provider value={value}>
      <div className="wr-ambient" style={{ '--wr-glow': THEME_BG[slide.theme] } as CSSProperties} />
      <div className="wr-stage">
        <button className="wr-arrow" onClick={prev} disabled={index === 0} aria-label="Poprzedni slajd">
          ←
        </button>
        <div
          className={`wr-frame wr-t-${slide.theme}`}
          data-wr-count={slides.length}
          data-wr-index={index}
          data-wr-slide={slide.id}
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={(event) => endPress(event, false)}
          onPointerCancel={(event) => endPress(event, true)}
          onPointerLeave={(event) => endPress(event, true)}
          onClick={onClick}
        >
          <section
            key={slide.id}
            className="wr-slide"
            aria-roledescription="slajd"
            aria-label={`Slajd ${index + 1} z ${slides.length}`}
          >
            {slide.node}
          </section>

          <div className="wr-bars" aria-hidden="true">
            {slides.map((s, i) => {
              const state = i < index ? 'is-done' : i === index ? (timed ? 'is-now' : 'is-now is-static') : ''
              const newAct = i > 0 && slides[i - 1].act !== s.act ? ' is-act' : ''
              return (
                <i key={s.id} className={state + newAct}>
                  {i === index && timed && (
                    <b
                      style={{ animationDuration: `${slide.seconds}s`, animationPlayState: paused ? 'paused' : 'running' }}
                      onAnimationEnd={next}
                    />
                  )}
                </i>
              )
            })}
          </div>

          <div className="wr-chrome">
            <span>{label}</span>
            {autoPlay && !reduced && (
              <button
                onClick={() => setUserPaused((p) => !p)}
                aria-label={userPaused ? 'Wznów' : 'Zatrzymaj'}
                aria-pressed={userPaused}
              >
                {userPaused ? '▶' : 'II'}
              </button>
            )}
          </div>
        </div>
        <button className="wr-arrow" onClick={next} disabled={index >= last} aria-label="Następny slajd">
          →
        </button>
      </div>
    </StoryContext.Provider>
  )
}
