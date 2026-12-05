// Login state from the backend gate (#339). /auth/* is outside /api, so plain fetch.
export interface Me {
  id: string | null
  username: string | null
  avatarHash: string | null
  isMember: boolean
  isAdmin: boolean
  // What this user may open beyond the dashboard itself. A feature they do not get is not
  // named at all, so a hidden one stays out of sight.
  features: string[]
}

export const FEATURE_WRAPPED = 'wrapped'

export function hasFeature(me: Me | null | undefined, feature: string): boolean {
  return me?.features?.includes(feature) ?? false
}

// Fired by fetchApi on 401/403 so the AuthGate re-reads /auth/me.
export const AUTH_CHANGED = 'wojtus:auth-changed'

export const authApi = {
  // null = not logged in.
  me: async (): Promise<Me | null> => {
    const res = await fetch('/auth/me')
    if (res.status === 401) return null
    if (!res.ok) throw new Error(`/auth/me ${res.status}`)
    return res.json() as Promise<Me>
  },
  logout: async (): Promise<void> => {
    await fetch('/auth/logout', { method: 'POST' })
    window.location.assign('/')
  },
  loginUrl: () => `/auth/login?returnUrl=${encodeURIComponent(window.location.pathname + window.location.search)}`,
}
