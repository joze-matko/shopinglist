import { config } from '@/config'
import { getAccessToken, markSessionExpired, refreshSession } from '@/auth/session'
import type { ApiErrorDto } from './contracts'

export class ApiError extends Error {
  readonly status: number
  readonly code: string
  constructor(status: number, code: string, message?: string) {
    super(message ?? code)
    this.status = status
    this.code = code
  }
  get isTransient(): boolean {
    return this.status === 0 || this.status === 408 || this.status === 429 || this.status >= 500
  }
}

export interface ApiRequest {
  method?: 'GET' | 'POST' | 'PATCH' | 'PUT' | 'DELETE'
  body?: unknown
  headers?: Record<string, string>
  signal?: AbortSignal
}

/**
 * Authenticated API call. Adds the bearer token, a correlation id and a custom header that forces
 * a CORS preflight (CSRF defence). Retries once after refreshing an expired access token.
 */
export async function apiFetch(path: string, req: ApiRequest = {}): Promise<Response> {
  const attempt = async (): Promise<Response> => {
    const token = await getAccessToken()
    if (!token) throw new ApiError(401, 'not_authenticated')
    const headers: Record<string, string> = {
      Authorization: `Bearer ${token}`,
      'X-Requested-With': 'shoppinglist',
      'X-Correlation-Id': crypto.randomUUID(),
      ...req.headers,
    }
    if (req.body !== undefined) headers['Content-Type'] = 'application/json'
    try {
      return await fetch(`${config.apiBaseUrl}/api/${path}`, {
        method: req.method ?? 'GET',
        headers,
        body: req.body === undefined ? undefined : JSON.stringify(req.body),
        signal: req.signal,
      })
    } catch (e) {
      if ((e as Error).name === 'AbortError') throw e
      throw new ApiError(0, 'network_error')
    }
  }
  let res = await attempt()
  if (res.status === 401) {
    if (await refreshSession()) res = await attempt()
    if (res.status === 401) {
      markSessionExpired()
      throw new ApiError(401, 'not_authenticated')
    }
  }
  if (!res.ok && res.status !== 304) {
    let err: ApiErrorDto = { code: `http_${res.status}` }
    try {
      err = (await res.json()) as ApiErrorDto
    } catch {
      /* non-JSON error */
    }
    throw new ApiError(res.status, err.code, err.message)
  }
  return res
}

export async function apiJson<T>(path: string, req: ApiRequest = {}): Promise<T> {
  const res = await apiFetch(path, req)
  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}
