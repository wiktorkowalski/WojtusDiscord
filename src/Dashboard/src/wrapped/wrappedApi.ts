import { fetchApi } from '../api/client'
import type { WrappedIndex, WrappedPersonal, WrappedServer } from './types'

// Every route is behind the Admin policy for now: a non-admin gets 403.
export const wrappedApi = {
  index: () => fetchApi<WrappedIndex>('/wrapped'),
  server: (period: string) => fetchApi<WrappedServer>(`/wrapped/${encodeURIComponent(period)}`),
  // Answers 404 when the member has nothing in the guild.
  personal: (period: string, memberId: string) =>
    fetchApi<WrappedPersonal>(`/wrapped/${encodeURIComponent(period)}/members/${encodeURIComponent(memberId)}`),
}
