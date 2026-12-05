import { useCallback, useEffect, useMemo } from 'react'
import type { ReactNode } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { authApi } from '../api/authApi'
import { periodName, spec } from './deckShared'
import { Kicker, Typing } from './parts'
import { buildPersonalDeck } from './personalDeck'
import { buildServerDeck } from './serverDeck'
import { StoryPlayer } from './StoryPlayer'
import type { SlideSpec, StoryView } from './story'
import { wrappedApi } from './wrappedApi'
import './wrapped.css'

const FIVE_MINUTES = 5 * 60_000

function isNotFound(error: unknown): boolean {
  return error instanceof Error && error.message.startsWith('API 404')
}

function Loading() {
  return (
    <>
      <Kicker>Wojtuś Wrapped</Kicker>
      <div className="wr-center">
        <h2 className="wr-h">Chwila. Przeglądam notatki.</h2>
        <Typing />
      </div>
    </>
  )
}

function Problem({ title, text, action }: { title: string; text: string; action: { label: string; run: () => void } | null }) {
  return (
    <>
      <Kicker>Wojtuś Wrapped</Kicker>
      <div className="wr-center">
        <h2 className="wr-h">{title}</h2>
        <p className="wr-p">{text}</p>
        {action !== null && (
          <div className="wr-actions" style={{ justifyContent: 'flex-start' }}>
            <button className="wr-btn" onClick={action.run}>
              {action.label}
            </button>
          </div>
        )}
      </div>
    </>
  )
}

// The hidden Wrapped page: a full-screen story outside the dashboard shell. The route is
// mounted for admins only (App.tsx) and every /api/wrapped call is behind the Admin policy.
// URL: /wrapped/:period?view=me|server&member=<discord id>&s=<slide index>.
export default function WrappedPage() {
  const { period: periodParam } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()

  const { data: me } = useQuery({ queryKey: ['me'], queryFn: authApi.me, staleTime: 60_000 })
  // A story must not reshuffle under the viewer: no refetch when the window gets focus back.
  const index = useQuery({ queryKey: ['wrapped', 'index'], queryFn: wrappedApi.index, staleTime: FIVE_MINUTES, refetchOnWindowFocus: false })
  const period = periodParam ?? index.data?.defaultPeriod ?? null

  const server = useQuery({
    queryKey: ['wrapped', 'server', period],
    queryFn: () => wrappedApi.server(period ?? ''),
    enabled: period !== null,
    staleTime: FIVE_MINUTES,
    refetchOnWindowFocus: false,
    retry: false,
  })

  const directory = useMemo(
    () => [...(server.data?.members ?? [])].sort((a, b) => b.messages - a.messages || a.member.name.localeCompare(b.member.name, 'pl')),
    [server.data],
  )

  // Default: your own story when you are in the directory, the server's otherwise.
  const ownId = me?.id != null && directory.some((entry) => entry.member.id === me.id) ? me.id : null
  const memberParam = params.get('member')
  const memberId = memberParam ?? ownId
  const viewParam = params.get('view')
  const view: StoryView = viewParam === 'server' || memberId === null ? 'server' : 'me'

  const personal = useQuery({
    queryKey: ['wrapped', 'personal', period, memberId],
    queryFn: () => wrappedApi.personal(period ?? '', memberId ?? ''),
    enabled: period !== null && view === 'me' && memberId !== null,
    staleTime: FIVE_MINUTES,
    refetchOnWindowFocus: false,
    retry: false,
  })

  const go = useCallback(
    (next: { period?: string; view?: StoryView; member?: string }) => {
      const target = next.period ?? period
      if (target === null) return
      const query = new URLSearchParams()
      const member = next.member ?? memberParam
      query.set('view', next.view ?? view)
      if (member) query.set('member', member)
      void navigate({ pathname: `/wrapped/${target}`, search: `?${query.toString()}` })
    },
    [navigate, period, view, memberParam],
  )

  const close = useCallback(() => void navigate('/'), [navigate])
  const switchView = useCallback((target: StoryView) => go({ view: target }), [go])

  useEffect(() => {
    const before = document.title
    document.title = 'Wojtuś Wrapped'
    return () => {
      document.title = before
    }
  }, [])

  const refetchIndex = index.refetch
  const refetchServer = server.refetch
  const refetchPersonal = personal.refetch
  const defaultPeriod = index.data?.defaultPeriod ?? null

  const { slides, state } = useMemo<{ slides: SlideSpec[]; state: string }>(() => {
    const single = (id: string, node: ReactNode) => ({ slides: [spec(id, 'intro', 'ink', 0, node)], state: id })

    if (index.isError && period === null) {
      return single(
        'error',
        <Problem
          title="Nie mogę dobrać się do notatek."
          text="Spróbuj jeszcze raz za chwilę. To na pewno nie twoja wina. Chyba."
          action={{ label: 'Spróbuj ponownie', run: () => void refetchIndex() }}
        />,
      )
    }
    if (period === null || server.isPending) return single('loading', <Loading />)
    if (server.isError) {
      return isNotFound(server.error)
        ? single(
            'missing',
            <Problem
              title="Takiego roku nie mam w kronice."
              text="Wybierz inny rok z listy na górze albo wróć do bieżącego."
              action={defaultPeriod !== null ? { label: 'Pokaż bieżący rok', run: () => go({ period: defaultPeriod }) } : null}
            />,
          )
        : single(
            'error',
            <Problem
              title="Coś mi się rozsypało."
              text="Nie udało się policzyć tego Wrapped. Spróbuj jeszcze raz."
              action={{ label: 'Spróbuj ponownie', run: () => void refetchServer() }}
            />,
          )
    }

    if (view === 'server') return { slides: buildServerDeck(server.data), state: 'ready' }

    if (personal.isPending) return single('loading', <Loading />)
    if (personal.isError) {
      return isNotFound(personal.error)
        ? single(
            'blank',
            <Problem
              title="Tu mam pustą kartkę."
              text="Nie dlatego, że nic się nie działo. Po prostu o tej osobie nie mam w tym okresie żadnych notatek."
              action={{ label: 'Wrapped serwera', run: () => go({ view: 'server' }) }}
            />,
          )
        : single(
            'error',
            <Problem
              title="Coś mi się rozsypało."
              text="Nie udało się policzyć tego Wrapped. Spróbuj jeszcze raz."
              action={{ label: 'Spróbuj ponownie', run: () => void refetchPersonal() }}
            />,
          )
    }
    return { slides: buildPersonalDeck(personal.data), state: 'ready' }
  }, [
    index.isError,
    period,
    server.isPending,
    server.isError,
    server.error,
    server.data,
    view,
    personal.isPending,
    personal.isError,
    personal.error,
    personal.data,
    defaultPeriod,
    go,
    refetchIndex,
    refetchServer,
    refetchPersonal,
  ])

  const deepLink = params.get('s')
  const initialIndex = deepLink === null ? 0 : Math.max(0, Number.parseInt(deepLink, 10) || 0)
  const autoPlay = deepLink === null && params.get('auto') !== '0'

  const who = view === 'me' ? (personal.data?.member.name ?? directory.find((entry) => entry.member.id === memberId)?.member.name ?? '') : (server.data?.guild.name ?? '')
  const label = server.data ? `${who} · ${periodName(server.data.period)}` : 'Wojtuś Wrapped'
  const years = index.data ? [...index.data.years].sort((a, b) => b.year - a.year) : []
  const viewingSelf = memberId !== null && memberId === ownId

  return (
    <div className="wr-root">
      <div className="wr-controls">
        <div className="wr-brand">
          Wojtuś Wrapped
          <small>podgląd · widzi tylko admin</small>
        </div>
        <select className="wr-select is-period" aria-label="Okres" value={period ?? ''} onChange={(event) => go({ period: event.target.value })}>
          {period !== null && !years.some((y) => String(y.year) === period) && period !== 'all' && <option value={period}>{period}</option>}
          {years.map((y) => (
            <option key={y.year} value={String(y.year)}>
              {y.year}
              {y.isComplete ? '' : ' · trwa'}
            </option>
          ))}
          <option value="all">Całość</option>
        </select>
        <div className="wr-seg" role="group" aria-label="Który Wrapped">
          <button aria-pressed={view === 'me'} disabled={memberId === null} onClick={() => go({ view: 'me' })}>
            {viewingSelf || memberId === null ? 'Ja' : 'Osoba'}
          </button>
          <button aria-pressed={view === 'server'} onClick={() => go({ view: 'server' })}>
            Serwer
          </button>
        </div>
        <select
          className="wr-select is-member"
          aria-label="Czyj Wrapped"
          value={memberId ?? ''}
          onChange={(event) => go({ view: 'me', member: event.target.value })}
        >
          <option value="" disabled>
            kto?
          </option>
          {memberId !== null && !directory.some((entry) => entry.member.id === memberId) && <option value={memberId}>{memberId}</option>}
          {directory.map((entry) => (
            <option key={entry.member.id} value={entry.member.id}>
              {entry.member.name}
            </option>
          ))}
        </select>
        <Link className="wr-iconbtn" to="/" aria-label="Zamknij Wrapped">
          ×
        </Link>
      </div>
      <StoryPlayer
        key={`${period}|${view}|${memberId}|${state}`}
        slides={slides}
        label={label}
        initialIndex={state === 'ready' ? initialIndex : 0}
        autoPlay={autoPlay}
        onClose={close}
        switchView={state === 'ready' && (view === 'me' || memberId !== null) ? switchView : null}
      />
    </div>
  )
}
