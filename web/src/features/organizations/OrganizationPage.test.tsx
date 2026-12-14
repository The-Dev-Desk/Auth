// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { OrganizationPage } from './OrganizationPage'

afterEach(cleanup)

it('creates an invitation for the selected tenant with a non-owner role', async () => {
  const mockApi = vi.fn(async (path: string, _options?: Parameters<ApiRequest>[1]) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Owner' }], nextCursor: null }
    if (path.startsWith('/users')) return {
      items: [{ id: 'member', displayName: 'Alex', email: 'alex@example.test', status: 'active' }],
      nextCursor: null,
    }
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['invitation.write'] },
      { id: 'user', code: 'User', permissions: [] },
    ]
    return {}
  })

  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/organizations/org']}>
        <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )
  const table = await screen.findByRole('table', { name: 'Organization members' })
  expect(within(table).getByRole('columnheader', { name: 'Email' })).toBeTruthy()
  expect(within(table).getByRole('row', { name: /Alex alex@example.test active/ })).toBeTruthy()
  fireEvent.change(await screen.findByRole('textbox', { name: /Email/ }), { target: { value: 'member@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: /Role/ }))
  expect(screen.queryByRole('option', { name: 'Owner' })).toBeNull()
  fireEvent.click(screen.getByRole('option', { name: 'User' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/invitations', expect.objectContaining({
    method: 'POST',
    tenantId: 'org',
    idempotencyKey: expect.any(String),
    body: expect.objectContaining({ email: 'member@example.test', roleId: 'user', expiresAt: expect.any(String) }),
  })))
})

it('explains when invitation creation is unavailable', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Owner' }], nextCursor: null } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['invitation.write'] },
      { id: 'user', code: 'User', permissions: [] },
    ] as T
    throw new ApiError(404, undefined, 'Request failed (404)')
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/organizations/org']}>
        <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText('No members are available to display.')).toBeTruthy()
  fireEvent.change(await screen.findByRole('textbox', { name: /Email/ }), { target: { value: 'member@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: /Role/ }))
  fireEvent.click(screen.getByRole('option', { name: 'User' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  expect(await screen.findByText(/Invitations are unavailable or your access has changed/)).toBeTruthy()
})
