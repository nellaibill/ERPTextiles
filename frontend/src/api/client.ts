import { useAuth } from '../auth/store'

export type Problem = { title?: string; status?: number; errors?: Record<string, string[]> }

export class ApiError extends Error {
  status: number
  errors?: Record<string, string[]>
  constructor(status: number, problem: Problem) {
    // The reasons themselves, not just "Please correct the highlighted fields.": most screens have no field to highlight.
    const reasons = [...new Set(Object.values(problem.errors ?? {}).flat())]
    super(reasons.length ? reasons.join(' ') : problem.title || `Request failed (${status})`)
    this.status = status
    this.errors = problem.errors
  }
}

export type Params = Record<string, string | number | boolean | null | undefined>

const BASE = '/api/v1'

function buildUrl(url: string, params?: Params) {
  const u = new URL(BASE + url, window.location.origin)
  for (const [k, v] of Object.entries(params ?? {})) {
    if (v !== undefined && v !== null && v !== '') u.searchParams.set(k, String(v))
  }
  return u.pathname + u.search
}

let refreshing: Promise<boolean> | null = null

/** A random id for this browser, kept for good: the server counts devices against the plan's limit with it. */
export function deviceId(): string {
  const KEY = 'allbiz-device-id'
  let id = localStorage.getItem(KEY)
  if (!id) {
    id = crypto.randomUUID?.() ?? `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`
    localStorage.setItem(KEY, id)
  }
  return id
}

/** Swaps the refresh token for a new pair. Concurrent callers share one request. */
async function refresh(): Promise<boolean> {
  const { refreshToken, setSession, clear } = useAuth.getState()
  if (!refreshToken) return false
  refreshing ??= (async () => {
    try {
      const res = await fetch(BASE + '/auth/refresh', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Device-Id': deviceId() },
        body: JSON.stringify({ refreshToken }),
      })
      if (!res.ok) {
        clear()
        return false
      }
      setSession(await res.json())
      return true
    } finally {
      setTimeout(() => (refreshing = null), 0)
    }
  })()
  return refreshing
}

async function request<T>(method: string, url: string, body?: unknown, params?: Params, asBlob = false, retried = false): Promise<T> {
  const { accessToken, branchId } = useAuth.getState()
  const headers: Record<string, string> = { 'X-Device-Id': deviceId() }
  if (body !== undefined && !(body instanceof FormData)) headers['Content-Type'] = 'application/json'
  if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`
  if (branchId) headers['X-Branch-Id'] = String(branchId)

  const res = await fetch(buildUrl(url, params), {
    method,
    headers,
    body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
  })

  if (res.status === 401 && !retried && !url.startsWith('/auth/login')) {
    if (await refresh()) return request<T>(method, url, body, params, asBlob, true)
  }
  if (!res.ok) {
    let problem: Problem = {}
    try {
      problem = await res.json()
    } catch {
      /* not JSON */
    }
    throw new ApiError(res.status, problem)
  }
  if (res.status === 204) return undefined as T
  if (asBlob) return (await res.blob()) as T
  return (await res.json()) as T
}

export const api = {
  get: <T>(url: string, params?: Params) => request<T>('GET', url, undefined, params),
  post: <T>(url: string, body?: unknown, params?: Params) => request<T>('POST', url, body ?? {}, params),
  put: <T>(url: string, body?: unknown) => request<T>('PUT', url, body ?? {}),
  del: (url: string) => request<void>('DELETE', url),
  /** Downloads a file (Excel export, templates) and saves it in the browser. */
  download: async (url: string, filename: string, params?: Params) => {
    const blob = await request<Blob>('GET', url, undefined, params, true)
    const a = document.createElement('a')
    a.href = URL.createObjectURL(blob)
    a.download = filename
    a.click()
    URL.revokeObjectURL(a.href)
  },
}

export type Paged<T> = { items: T[]; total: number; page: number; pageSize: number }
