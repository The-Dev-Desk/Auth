// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { Organizations } from './Organizations'

it('onboards an unregistered identity with an idempotency key', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockResolvedValue({ organizationId: 'new-org' })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) =>
    await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={api} subject="test-subject" /></MemoryRouter>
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
