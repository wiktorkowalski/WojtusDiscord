import { createContext, useContext, useSyncExternalStore } from 'react'
import type { ReactNode } from 'react'

// Colour dramaturgy: every act has its family, quiz slides are always "quiz" and the finale
// is always black and gold, so a colour change reads as a chapter change.
export type Theme = 'ink' | 'cobalt' | 'ice' | 'magenta' | 'tang' | 'mint' | 'lilac' | 'sun' | 'night' | 'quiz' | 'gold'

export type Act = 'intro' | 'numbers' | 'words' | 'people' | 'after' | 'finale'

export const THEME_BG: Record<Theme, string> = {
  ink: '#f7c61b',
  cobalt: '#2f44e6',
  ice: '#fff8ea',
  magenta: '#d6247f',
  tang: '#ff6a2b',
  mint: '#79e2b4',
  lilac: '#b7a3ff',
  sun: '#f7c61b',
  night: '#6a5cff',
  quiz: '#6a31f0',
  gold: '#f3c653',
}

export interface SlideSpec {
  /** Stable within a deck: the React key and the id a quiz stores its answer under. */
  id: string
  act: Act
  theme: Theme
  /** Seconds before the story moves on by itself; 0 = waits for a tap (quiz, card, outro). */
  seconds: number
  node: ReactNode
}

export type StoryView = 'me' | 'server'

export interface StoryValue {
  /** prefers-reduced-motion: numbers render final, nothing auto-advances. */
  reduced: boolean
  paused: boolean
  /** Quiz results of this run, by slide id. */
  answers: Readonly<Record<string, boolean>>
  answer: (quizId: string, correct: boolean) => void
  restart: () => void
  /** Jump to the other story; null when there is no other story to show. */
  switchView: ((view: StoryView) => void) | null
}

export const StoryContext = createContext<StoryValue | null>(null)

export function useStory(): StoryValue {
  const value = useContext(StoryContext)
  if (value === null) throw new Error('useStory must be used inside <StoryPlayer>')
  return value
}

const REDUCED = '(prefers-reduced-motion: reduce)'

function subscribeReduced(onChange: () => void): () => void {
  const media = window.matchMedia(REDUCED)
  media.addEventListener('change', onChange)
  return () => media.removeEventListener('change', onChange)
}

export function useReducedMotion(): boolean {
  return useSyncExternalStore(
    subscribeReduced,
    () => window.matchMedia(REDUCED).matches,
    () => false,
  )
}
