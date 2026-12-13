// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'
import { allPages, ApiError, createApi, type ApiRequest } from './api'

afterEach(() => vi.restoreAllMocks())

describe('API client', () => {
  it('sends the bearer token and tenant selector without credentials', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 200 }))
    const api = createApi(async () => 'access-token')
    await api('/invitations', { method: 'POST', tenantId: 'tenant', idempotencyKey: 'key', body: { email: 'person@example.test' } })
    const [url, options] = fetchMock.mock.calls[0]
    expect(url).toBe('/v1/invitations')
    const headers = options?.headers as Headers
    expect(headers.get('Authorization')).toBe('Bearer access-token')
    expect(headers.get('X-Tenant-Id')).toBe('tenant')
    expect(headers.get('Idempotency-Key')).toBe('key')
    expect(options?.credentials).toBe('omit')
    expect(options?.redirect).toBe('error')
    expect(options?.body).toBe('{"email":"person@example.test"}')
  })

  it('retains the problem type for MFA and verification errors', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
      JSON.stringify({ type: 'urn:identity:errors:mfa-required', title: 'Multi-factor authentication required' }),
      { status: 403, headers: { 'content-type': 'application/problem+json' } },
    ))
    await expect(createApi(async () => 'token')('/me')).rejects.toMatchObject({
      status: 403, problemType: 'urn:identity:errors:mfa-required',
    } satisfies Partial<ApiError>)
  })

  it('follows opaque pagination cursors', async () => {
    const api = vi.fn()
      .mockResolvedValueOnce({ items: [1], nextCursor: 'opaque+/=' })
      .mockResolvedValueOnce({ items: [2], nextCursor: null })
    await expect(allPages(api as ApiRequest, '/users', 'tenant')).resolves.toEqual([1, 2])
    expect(api.mock.calls[1]).toEqual(['/users?pageSize=100&cursor=opaque%2B%2F%3D', { tenantId: 'tenant' }])
  })
})
