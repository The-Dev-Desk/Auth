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

afterEach(cleanup)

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

it.each([false, undefined])('requires email verification before showing the onboarding form (%s)', async (emailVerified) => {
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified={emailVerified} /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.queryByRole('textbox', { name: /Organization name/ })).toBeNull()
  expect(mockApi).toHaveBeenCalledTimes(1)
  expect(mockApi).toHaveBeenCalledWith('/me')
})

it('shows onboarding when the refreshed identity becomes verified', async () => {
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const page = (emailVerified: boolean) => (
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified={emailVerified} /></MemoryRouter>
    </QueryClientProvider>
  )
  const { rerender } = render(page(false))

  expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  rerender(page(true))
  expect(screen.getByRole('textbox', { name: /Organization name/ })).toBeTruthy()
})
