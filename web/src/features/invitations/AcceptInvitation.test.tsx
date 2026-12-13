// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { expect, it, vi } from 'vitest'
import { AcceptInvitation } from './AcceptInvitation'
import { captureInvitation, getInvitation } from './invitationToken'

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
