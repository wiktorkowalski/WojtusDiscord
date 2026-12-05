import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useStory } from './story'

export interface QuizOption {
  key: string
  label: string
  visual?: ReactNode
}

export interface QuizProps {
  /** The slide id: the answer of this run is stored under it. */
  id: string
  question: string
  options: QuizOption[]
  answer: number
  right: ReactNode
  wrong: ReactNode
  /** The reveal: shown under the tiles once an answer is in. */
  children?: ReactNode
}

const SUSPENSE_MS = 550

// Guess, then see: four tiles, one tap, a beat of suspense, the truth. Renders a fragment, so
// its parts are direct children of the slide and rise in like everything else.
export function Quiz({ id, question, options, answer, right, wrong, children }: QuizProps) {
  const { answers, answer: record, reduced } = useStory()
  const [chosen, setChosen] = useState<number | null>(null)
  const [revealed, setRevealed] = useState(false)
  const timer = useRef(0)

  const played = id in answers
  const shown = revealed || (played && chosen === null)
  const correct = chosen === null ? answers[id] === true : chosen === answer

  const choose = (option: number) => {
    if (chosen !== null || played || option >= options.length) return
    setChosen(option)
    record(id, option === answer)
    if (reduced) setRevealed(true)
    else timer.current = window.setTimeout(() => setRevealed(true), SUSPENSE_MS)
  }

  useEffect(() => () => window.clearTimeout(timer.current), [])

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key >= '1' && event.key <= '4') choose(Number(event.key) - 1)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  return (
    <>
      <h2 className="wr-h">{question}</h2>
      <div className="wr-quiz">
        {options.map((option, i) => {
          const state = shown
            ? i === answer
              ? ' is-right'
              : i === chosen
                ? ' is-wrong'
                : ' is-dim'
            : i === chosen
              ? ' is-wait'
              : ''
          return (
            <button key={option.key} className={`wr-tile${state}`} disabled={chosen !== null || played} onClick={() => choose(i)}>
              <kbd>{i + 1}</kbd>
              {option.visual}
              <span>{option.label}</span>
              {shown && i === answer && <mark aria-label="dobra odpowiedź">✓</mark>}
              {shown && i === chosen && i !== answer && <mark aria-label="pudło">✗</mark>}
            </button>
          )
        })}
      </div>
      {shown ? (
        <p className="wr-p wr-verdict">{correct ? right : wrong}</p>
      ) : (
        <p className="wr-hint">stuknij odpowiedź · klawisze 1–{options.length}</p>
      )}
      {shown && children}
    </>
  )
}
