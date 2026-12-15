// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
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
      { id: 'owner', code: 'Owner', permissions: ['invitation.write', 'user.read'] },
      { id: 'user', code: 'User', permissions: ['user.read'] },
      { id: 'read-only', code: 'ReadOnly', permissions: [] },
    ]
    if (path === '/capabilities') return { invitationsEnabled: true }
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
  expect(within(table).getByRole('row', { name: /Alex alex@example.test Active/ })).toBeTruthy()
  fireEvent.change(await screen.findByRole('textbox', { name: /Email/ }), { target: { value: 'member@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: /Role/ }))
  expect(screen.queryByRole('option', { name: 'Owner' })).toBeNull()
  expect(screen.getByRole('option', { name: 'Read only' })).toBeTruthy()
  fireEvent.click(screen.getByRole('option', { name: 'User' }))
  expect(screen.getByText('Permissions: view users.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/invitations', expect.objectContaining({
    method: 'POST',
    tenantId: 'org',
    idempotencyKey: expect.any(String),
    body: expect.objectContaining({ email: 'member@example.test', roleId: 'user', expiresAt: expect.any(String) }),
  })))
})

it('only offers delegable invitation roles and disables a selection when grants change', async () => {
  const manager = { id: 'manager', code: 'Manager', permissions: ['invitation.write', 'user.read'] }
  const roles = [
    { id: 'owner', code: 'Owner', permissions: [] },
    { id: 'admin', code: 'Admin', permissions: ['user.delete'] },
    manager,
    { id: 'user', code: 'User', permissions: ['user.read'] },
    { id: 'read-only', code: 'ReadOnly', permissions: [] },
  ]
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Manager' }], nextCursor: null } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return roles as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/organizations/org']}>
        <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.change(await screen.findByRole('textbox', { name: /Email/ }), { target: { value: 'member@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: /Role/ }))
  expect(screen.queryByRole('option', { name: 'Owner' })).toBeNull()
  expect(screen.queryByRole('option', { name: 'Admin' })).toBeNull()
  expect(screen.getByRole('option', { name: 'Read only' })).toBeTruthy()
  fireEvent.click(screen.getByRole('option', { name: 'User' }))
  expect(screen.getByRole('button', { name: 'Send invitation' }).hasAttribute('disabled')).toBe(false)

  act(() => client.setQueryData(['roles', 'test-subject', 'org'], roles.map((role) =>
    role.id === 'manager' ? { ...role, permissions: ['invitation.write'] } : role)))
  await waitFor(() => expect(screen.getByRole('button', { name: 'Send invitation' }).hasAttribute('disabled')).toBe(true))
})

it('explains when invitation creation is unavailable', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Owner' }], nextCursor: null } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['invitation.write'] },
      { id: 'user', code: 'User', permissions: [] },
    ] as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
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

it('does not offer invitations when the server says they are disabled', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Owner' }], nextCursor: null } as T
    if (path.startsWith('/users')) return { items: [{ id: 'member', displayName: 'member@example.test', email: 'member@example.test', status: 'active' }], nextCursor: null } as T
    if (path === '/roles') return [{ id: 'owner', code: 'Owner', permissions: ['invitation.write'] }] as T
    if (path === '/capabilities') return { invitationsEnabled: false } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/organizations/org']}>
        <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText('Invitations are not available in this environment.')).toBeTruthy()
  expect(screen.getByRole('row', { name: /Not provided member@example.test Active/ })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Send invitation' })).toBeNull()
})

it.each(['request failed', 'invalid response'])('reports a capability check %s without offering a misleading invitation form', async (failure) => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'org', name: 'Example', role: 'Owner' }], nextCursor: null } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [{ id: 'owner', code: 'Owner', permissions: ['invitation.write'] }] as T
    if (path === '/capabilities' && failure === 'invalid response') return {} as T
    throw new ApiError(503, undefined, 'Unavailable')
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/organizations/org']}>
        <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText(/Could not check whether invitations are available/)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Send invitation' })).toBeNull()
})
