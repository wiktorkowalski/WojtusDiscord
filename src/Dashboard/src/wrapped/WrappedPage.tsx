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

// The Wrapped page: a full-screen story outside the dashboard shell. The route is mounted only
// for somebody who may open Wrapped (App.tsx) and every /api/wrapped call is behind the Wrapped
// policy; whose personal story the viewer may open travels with the index (access).
// URL: /wrapped/:period?view=me|server&member=<discord id>&s=<slide index>. "member" is the
// admin's preview: anybody else gets their own story, whatever the link says.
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
    refetchOnReconnect: false,
    retry: false,
  })

  const directory = useMemo(
    () => [...(server.data?.members ?? [])].sort((a, b) => b.messages - a.messages || a.member.name.localeCompare(b.member.name, 'pl')),
    [server.data],
  )

  const access = index.data?.access ?? null
  const seesEveryone = access?.seesEveryone === true
  const myId = me?.id ?? null
  // Default: your own story when you are in the directory, the server's otherwise.
  const ownId = myId !== null && directory.some((entry) => entry.member.id === myId) ? myId : null
  const memberParam = seesEveryone ? params.get('member') : null
  const viewParam = params.get('view')
  // Asked for by name ("Ja" in a year the viewer sat out), a story may turn out to be a blank page.
  const memberId = memberParam ?? ownId ?? (viewParam === 'me' ? myId : null)
  const view: StoryView = viewParam === 'server' || memberId === null ? 'server' : 'me'

  const personal = useQuery({
    queryKey: ['wrapped', 'personal', period, memberId],
    queryFn: () => wrappedApi.personal(period ?? '', memberId ?? ''),
    // Not before the index says whose story this viewer may open.
    enabled: period !== null && view === 'me' && memberId !== null && !index.isPending,
    staleTime: FIVE_MINUTES,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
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
    if (period === null || index.isPending || server.isPending) return single('loading', <Loading />)
    // No data, not isError: a failed refetch must not throw a running story away.
    if (server.data === undefined) {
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

    const own = memberId !== null && memberId === myId

    if (personal.isPending) return single('loading', <Loading />)
    if (personal.data === undefined) {
      return isNotFound(personal.error)
        ? single(
            'blank',
            <Problem
              title="Tu mam pustą kartkę."
              text={`Nie dlatego, że nic się nie działo. Po prostu ${own ? 'o tobie' : 'o tej osobie'} nie mam w tym okresie żadnych notatek.`}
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
    // Who else can open this story is said on its cover, and only to its owner.
    const privacy = !own || access === null || !access.openToMembers ? null : access.ownerOnly ? 'owner' : 'admins'
    return { slides: buildPersonalDeck(personal.data, privacy), state: 'ready' }
  }, [
    index.isError,
    index.isPending,
    access,
    memberId,
    myId,
    period,
    server.isPending,
    server.error,
    server.data,
    view,
    personal.isPending,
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
  const viewingSelf = memberId !== null && memberId === myId
  // Who else sees this page, said plainly: nobody but an admin before the premiere.
  const brandNote = access === null ? null : !access.openToMembers ? 'podgląd · widzi tylko admin' : seesEveryone ? 'admin · widzisz wszystkich' : null

  return (
    <div className="wr-root">
      <div className="wr-controls">
        <div className="wr-brand">
          Wojtuś Wrapped
          {brandNote !== null && <small>{brandNote}</small>}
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
          <button aria-pressed={view === 'me'} disabled={memberId === null && myId === null} onClick={() => go({ view: 'me' })}>
            {viewingSelf || memberId === null ? 'Ja' : 'Osoba'}
          </button>
          <button aria-pressed={view === 'server'} onClick={() => go({ view: 'server' })}>
            Serwer
          </button>
        </div>
        {seesEveryone && (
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
        )}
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
        switchView={state === 'ready' && (view === 'me' || memberId !== null || myId !== null) ? switchView : null}
      />
    </div>
  )
}
