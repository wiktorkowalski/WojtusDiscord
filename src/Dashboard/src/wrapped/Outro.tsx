import { guildIconUrl } from '../ui/cdn'
import { initials } from '../ui/format'
import { useState } from 'react'
import type { CSSProperties } from 'react'
import { useStory } from './story'
import type { StoryView } from './story'
import type { WrappedGuild } from './types'

// The last slide's buttons: the other story, or once more from the top.
export function OutroActions({ other }: { other: StoryView | null }) {
  const { restart, switchView } = useStory()
  return (
    <div className="wr-actions">
      {other !== null && switchView !== null && (
        <button className="wr-btn" onClick={() => switchView(other)}>
          {other === 'server' ? 'Wrapped serwera →' : 'Mój Wrapped →'}
        </button>
      )}
      <button className="wr-btn is-ghost" onClick={restart}>
        Od nowa ↺
      </button>
    </div>
  )
}

// "Samoświadomość 2/3": only when at least two quizzes were played.
export function QuizScore() {
  const { answers } = useStory()
  const results = Object.values(answers)
  if (results.length < 2) return null
  return (
    <p className="wr-note" style={{ textAlign: 'center' }}>
      Samoświadomość: {results.filter(Boolean).length}/{results.length} w quizach.
    </p>
  )
}

export function GuildIcon({ guild, size }: { guild: WrappedGuild; size?: string }) {
  const [failed, setFailed] = useState(false)
  const url = guildIconUrl(guild.id, guild.iconHash, 128)
  return (
    <span className="wr-avatar" style={size ? ({ '--s': size } as CSSProperties) : undefined}>
      {url !== null && !failed ? <img src={url} alt="" draggable={false} onError={() => setFailed(true)} /> : <b>{initials(guild.name) || 'W'}</b>}
    </span>
  )
}
