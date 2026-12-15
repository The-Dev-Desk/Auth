export class ApiError extends Error {
  readonly status: number
  readonly problemType: string | undefined

  constructor(
    status: number,
    problemType: string | undefined,
    message: string,
  ) {
    super(message)
    this.status = status
    this.problemType = problemType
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
export type TenantUser = { id: string; displayName: string; email: string; status: string; version: number }
export type Role = { id: string; code: string; permissions: string[] }

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PATCH' | 'DELETE'
  body?: object
  tenantId?: string
  idempotencyKey?: string
  expectedVersion?: number
}

export type ApiRequest = <T>(path: string, options?: RequestOptions) => Promise<T>

export function createApi(getToken: () => Promise<string>): ApiRequest {
  return async <T>(path: string, options: RequestOptions = {}): Promise<T> => {
    const token = await getToken()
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
    })
    if (!response.ok) {
      const problem: { type?: string; title?: string } =
        response.headers.get('content-type')?.includes('application/problem+json')
          ? await response.json()
          : {}
      throw new ApiError(response.status, problem.type, problem.title || `Request failed (${response.status})`)
    }
    if (response.status === 204) return undefined as T
    return await response.json() as T
  }
}

export async function allPages<T>(api: ApiRequest, path: string, tenantId?: string): Promise<T[]> {
  const items: T[] = []
  let cursor: string | null = null
  do {
    const params = new URLSearchParams({ pageSize: '100' })
    if (cursor) params.set('cursor', cursor)
    const page: Page<T> = await api(`${path}?${params}`, { tenantId })
    items.push(...page.items)
    cursor = page.nextCursor
  } while (cursor)
  return items
}
