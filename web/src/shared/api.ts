export class ApiError extends Error {
  readonly status: number
  readonly problemType: string | undefined
  readonly retryAt: number | undefined

  constructor(
    status: number,
    problemType: string | undefined,
    message: string,
    retryAt?: number,
  ) {
    super(message)
    this.status = status
    this.problemType = problemType
    this.retryAt = retryAt
  }
}

export function isEmailNotVerified(error: unknown): boolean {
  return error instanceof ApiError && error.status === 403 &&
    error.problemType === 'urn:identity:errors:identity-not-verified'
}

export function isSessionError(error: unknown): boolean {
  if (error instanceof ApiError && error.status === 401) return true
  return error instanceof Error && 'error' in error && typeof error.error === 'string' &&
    ['login_required', 'consent_required', 'interaction_required', 'timeout', 'missing_refresh_token', 'invalid_grant'].includes(error.error)
}

export type Page<T> = { items: T[]; nextCursor: string | null }
export type Organization = { id: string; name: string; membershipId: string; role: string }
export type TenantUser = { id: string; email: string; status: string; version: number }
export type Role = { id: string; code: string; permissions: string[] }

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PATCH' | 'DELETE'
  body?: object
  tenantId?: string
  idempotencyKey?: string
  expectedVersion?: number
  signal?: AbortSignal
}

export type ApiRequest = <T>(path: string, options?: RequestOptions) => Promise<T>

function retryTime(response: Response): number | undefined {
  const value = response.headers.get('Retry-After')?.trim()
  if (!value) return undefined
  const now = Date.now()
  if (/^\d+$/.test(value)) {
    const time = now + Number(value) * 1000
    return Number.isSafeInteger(time) ? time : undefined
  }
  const date = Date.parse(value)
  if (!Number.isFinite(date)) return undefined
  const serverDate = Date.parse(response.headers.get('Date') ?? '')
  return now + Math.max(0, date - (Number.isFinite(serverDate) ? serverDate : now))
}

function limitGroup(path: string, method: string): string {
  if (method === 'GET' && (path.startsWith('/users?') || path.startsWith('/memberships?'))) return 'tenant-search'
  if (method === 'GET' && path.startsWith('/me/organizations?')) return 'organization-search'
  if (method === 'GET' && path.startsWith('/invitations?')) return 'invitation-search'
  if (method === 'GET' && path.startsWith('/audit-records?')) return 'audit-search'
  return `${method}:${path}`
}

export function createApi(getToken: () => Promise<string>): ApiRequest {
  const limits = new Map<string, ApiError>()
  return async <T>(path: string, options: RequestOptions = {}): Promise<T> => {
    const group = limitGroup(path, options.method ?? 'GET')
    const limit = limits.get(group)
    if (limit?.retryAt && limit.retryAt > Date.now()) throw limit
    if (limit) limits.delete(group)
    const token = await getToken()
    options.signal?.throwIfAborted()
    const headers = new Headers({ Authorization: `Bearer ${token}` })
    if (options.body) headers.set('Content-Type', 'application/json')
    if (options.tenantId) headers.set('X-Tenant-Id', options.tenantId)
    if (options.idempotencyKey) headers.set('Idempotency-Key', options.idempotencyKey)
    if (options.expectedVersion !== undefined) {
      if (!Number.isSafeInteger(options.expectedVersion) || options.expectedVersion < 0) throw new Error('Invalid resource version')
      headers.set('If-Match', `"${options.expectedVersion}"`)
    }
    const response = await fetch(`/v1${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body ? JSON.stringify(options.body) : undefined,
      cache: 'no-store',
      credentials: 'omit',
      redirect: 'error',
      signal: options.signal,
    })
    if (!response.ok) {
      const problem: { type?: string; title?: string } =
        response.headers.get('content-type')?.includes('application/problem+json')
          ? await response.json()
          : {}
      const error = new ApiError(response.status, problem.type, problem.title || `Request failed (${response.status})`,
        response.status === 429 ? retryTime(response) : undefined)
      if (error.retryAt && error.retryAt > Date.now() && error.retryAt > (limits.get(group)?.retryAt ?? 0)) limits.set(group, error)
      throw error
    }
    if (response.status === 204) return undefined as T
    return await response.json() as T
  }
}
