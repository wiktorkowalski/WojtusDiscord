import { fetchApi } from '../api/client'
import type { WrappedIndex, WrappedPersonal, WrappedServer } from './types'

// Every route is behind the Wrapped policy: 403 for somebody who may not open Wrapped (yet).
export const wrappedApi = {
  index: () => fetchApi<WrappedIndex>('/wrapped'),
  server: (period: string) => fetchApi<WrappedServer>(`/wrapped/${encodeURIComponent(period)}`),
  // Answers 404 when the member has nothing in the guild, 403 for a story the viewer may not open.
  personal: (period: string, memberId: string) =>
    fetchApi<WrappedPersonal>(`/wrapped/${encodeURIComponent(period)}/members/${encodeURIComponent(memberId)}`),
}
