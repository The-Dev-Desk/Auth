// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { Organizations } from './Organizations'

vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({ user: { email: 'member@example.test' } }),
}))

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

it('lists owned archived organizations and restores the selected version', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me') return { id: 'user' }
    if (path === '/capabilities') return { organizationDeletion: false }
    if (path.startsWith('/me/organizations')) return { items: [], nextCursor: null }
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null }
    return { version: 4 }
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi as ApiRequest} subject="test-subject" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText('Archived org')).toBeTruthy()
  expect(await screen.findByText('Automatic deletion is not configured.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Restore' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/organizations/archived/restore', {
    method: 'POST', expectedVersion: 3,
  }))
})

it('explains the recovery period when automatic deletion is enabled', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') return { organizationDeletion: true } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null } as T
    return { items: [], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/older archives without an archive date are retained/i)).toBeTruthy()
})

it('does not claim automatic deletion is disabled when its status cannot be checked', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') throw new Error('unavailable')
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null } as T
    return { items: [], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/could not check whether automatic deletion is enabled/i)).toBeTruthy()
  expect(screen.queryByText('Automatic deletion is not configured.')).toBeNull()
})

it('onboards an unregistered identity with an idempotency key', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockResolvedValue({ organizationId: 'new-org' })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) =>
    await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={api} subject="test-subject" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )
  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/onboarding/organizations', expect.objectContaining({
    method: 'POST',
    body: { organizationName: 'Example' },
    idempotencyKey: expect.any(String),
  })))
})

it('shows check-email guidance and resend instead of onboarding for an explicitly unverified identity', async () => {
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified={false} /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Check your email' })).toBeTruthy()
  expect(screen.queryByRole('textbox', { name: /Organization name/ })).toBeNull()
  expect(screen.getByRole('button', { name: 'Request another email' })).toBeTruthy()
  expect(mockApi).toHaveBeenCalledTimes(1)
  expect(mockApi).toHaveBeenCalledWith('/me')
})

it('allows onboarding when the email verification claim is missing', async () => {
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified={undefined} /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('textbox', { name: /Organization name/ })).toBeTruthy()
  expect(screen.getByText(/before creating your organization, verify/i)).toBeTruthy()
})

it('allows retrying onboarding after the provider verifies the email, without changing the request key', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockRejectedValueOnce(new ApiError(403, 'urn:identity:errors:identity-not-verified', 'Identity not verified'))
    .mockResolvedValue({ organizationId: 'new-org' })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/please verify your email, then try again/i)).toBeTruthy()
  const firstRequest = mockApi.mock.calls[1][1]
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  await waitFor(() => expect(mockApi.mock.calls[2][1]).toEqual(firstRequest))
})
