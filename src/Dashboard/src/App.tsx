import { lazy, Suspense } from 'react'
import { Outlet, Route, Routes } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { AuthGate, ProfileProvider, TopBar } from './ui'
import { authApi, FEATURE_WRAPPED, hasFeature } from './api/authApi'
import Overview from './pages/Overview'
import Timeline from './pages/Timeline'
import Stats from './pages/Stats'
import Memes from './pages/Memes'
import Entities from './pages/Entities'
import Tables from './pages/Tables'
import RawExplorer from './pages/RawExplorer'
import Placeholder from './components/Placeholder'

// Its own chunk: only somebody who may open Wrapped ever downloads its code.
const WrappedPage = lazy(() => import('./wrapped/WrappedPage'))

// The redesigned shell: a sticky TopBar nav + a profile slide-over (ProfileProvider)
// available to every page. Page bodies own their own layout/padding.
function Shell() {
  return (
    <ProfileProvider>
      <TopBar />
      <Outlet />
    </ProfileProvider>
  )
}

// Wojtuś Wrapped: a full-screen story outside the shell, mounted only for somebody /auth/me
// names the feature for (an admin, and from the premiere on every member of the guild).
// Anybody else gets exactly what an unknown address gives, so the page does not give itself
// away before its premiere. The real guard is the Wrapped policy on /api/wrapped; this one
// only keeps the page out of sight.
function WrappedGate() {
  const { data: me } = useQuery({ queryKey: ['me'], queryFn: authApi.me, staleTime: 60_000 })
  if (!hasFeature(me, FEATURE_WRAPPED)) {
    return (
      <ProfileProvider>
        <TopBar />
        <Placeholder title="Not found" />
      </ProfileProvider>
    )
  }
  return (
    <Suspense fallback={null}>
      <WrappedPage />
    </Suspense>
  )
}

function App() {
  return (
    <AuthGate>
      <Routes>
        <Route path="/wrapped" element={<WrappedGate />} />
        <Route path="/wrapped/:period" element={<WrappedGate />} />
        <Route element={<Shell />}>
          <Route path="/" element={<Overview />} />
          <Route path="/timeline" element={<Timeline />} />
          <Route path="/stats" element={<Stats />} />
          <Route path="/memes" element={<Memes />} />
          <Route path="/entities" element={<Entities />} />
          <Route path="/tables" element={<Tables />} />
          <Route path="/raw" element={<RawExplorer />} />
          <Route path="*" element={<Placeholder title="Not found" />} />
        </Route>
      </Routes>
    </AuthGate>
  )
}

export default App
