// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError } from '../../shared/api'
import { AcceptInvitation } from './AcceptInvitation'
import { captureInvitation, getInvitation } from './invitationToken'

afterEach(cleanup)

it('sends the invitation secret only in the acceptance body and clears it on success', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockResolvedValue({ organizationId: 'org' })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><AcceptInvitation api={api} subject="test-subject" /></MemoryRouter>
    </QueryClientProvider>,
  )
  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations/accept', { method: 'POST', body: { token: 'secret' } }))
  await waitFor(() => expect(getInvitation()).toBeNull())
})

it('explains an unavailable invitation without revealing its status', async () => {
  sessionStorage.clear()
  history.replaceState({}, '', '/invitations/accept#secret')
  captureInvitation()
  const api = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:resource-inaccessible', 'Resource not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><AcceptInvitation api={api} subject="test-subject" /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(screen.getByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByText(/Check that you signed in with the email/)).toBeTruthy()
  expect(getInvitation()).toBe('secret')
})
