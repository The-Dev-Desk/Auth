// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import axe from 'axe-core'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { OrganizationPage } from './OrganizationPage'

afterEach(cleanup)

it('organizes member actions and administration into accessible sections', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/organizations/org') return { id: 'org', name: 'Example', version: 1 } as T
    if (path.startsWith('/users?')) return { items: [
      { id: 'owner', email: 'owner@example.test', status: 'active' },
      { id: 'member', email: 'member@example.test', status: 'active' },
    ], nextCursor: null } as T
    if (path.startsWith('/memberships?')) return { items: [
      { id: 'owner-membership', userId: 'owner', role: 'Owner', isActive: true, version: 1 },
      { id: 'member-membership', userId: 'member', role: 'User', isActive: true, version: 2 },
    ], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['membership.read', 'membership.write', 'user.delete', 'invitation.read', 'invitation.write', 'organization.write', 'audit.read'] },
      { id: 'user', code: 'User', permissions: [] },
    ] as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    if (path.startsWith('/invitations?') || path.startsWith('/audit-records?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { baseElement } = render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org']}>
    <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  const remove = await screen.findByRole('button', { name: 'Remove member@example.test' }, { timeout: 3000 })
  expect(within(screen.getByRole('row', { name: /member@example.test/ })).getByRole('button', { name: 'Remove member@example.test' })).toBe(remove)
  expect(screen.getAllByText('member@example.test')).toHaveLength(1)
  expect(screen.queryByRole('button', { name: 'Remove owner@example.test' })).toBeNull()
  const axeOptions = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(remove)
  expect(within(screen.getByRole('dialog')).getByText(/account and other memberships are not deleted/)).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
  fireEvent.click(await screen.findByRole('tab', { name: 'Invitations' }))
  expect(await screen.findByRole('tab', { name: 'History' })).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(screen.getByRole('tab', { name: 'Settings' }))
  expect(await screen.findByRole('heading', { name: 'Organization settings' })).toBeTruthy()
  fireEvent.click(await screen.findByRole('button', { name: 'Transfer ownership' }))
  expect(await screen.findByRole('dialog', { name: 'Transfer ownership' })).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
  await screen.findByRole('tab', { name: 'Activity' })
  fireEvent.click(screen.getByRole('tab', { name: 'Activity' }))
  expect(await screen.findByRole('heading', { name: 'Audit history' })).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(screen.getByRole('button', { name: 'Invite user' }))
  expect(await screen.findByRole('dialog', { name: 'Invite a user' })).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
})

it('searches and pages members on the server', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'ReadOnly' }
    if (path.startsWith('/users')) return path.includes('cursor=next')
      ? { items: [{ id: 'second', email: 'second@example.test', status: 'active' }], nextCursor: null }
      : { items: [{ id: 'first', email: 'first@example.test', status: 'active' }], nextCursor: 'next' }
    if (path === '/roles') return [{ id: 'user', code: 'ReadOnly', permissions: [] }]
    throw new Error(`Unexpected request: ${path}`)
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org']}>
    <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={mockApi as ApiRequest} subject="test-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  expect(await screen.findByText('first@example.test')).toBeTruthy()
  expect(screen.getByText('Your role: Read only')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Next members' }))
  expect(await screen.findByText('second@example.test')).toBeTruthy()
  fireEvent.change(screen.getByRole('textbox', { name: 'Search members by email' }), { target: { value: 'Fir' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Search members by email' }), { target: { value: 'First' } })
  expect(screen.queryByText('second@example.test')).toBeNull()
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('search=Fir'), expect.anything())
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/users?pageSize=25&sort=email&search=First', expect.objectContaining({ tenantId: 'org', signal: expect.any(AbortSignal) })))
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('search=Fir&'), expect.anything())
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('search=First&cursor='), expect.anything())
  expect(screen.queryByRole('button', { name: 'Previous members' })).toBeNull()
})

it('does not replace newer member results with an older search response', async () => {
  let resolveOld: ((value: unknown) => void) | undefined
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'User' } as T
    if (path === '/roles') return [{ id: 'user', code: 'User', permissions: [] }] as T
    if (path.includes('search=old')) return await new Promise<unknown>((resolve) => { resolveOld = resolve }) as T
    if (path.includes('search=new')) return { items: [{ id: 'new', email: 'new@example.test', status: 'active' }], nextCursor: null } as T
    if (path.startsWith('/users?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org']}>
    <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  const input = await screen.findByRole('textbox', { name: 'Search members by email' })
  fireEvent.change(input, { target: { value: 'old' } })
  await waitFor(() => expect(resolveOld).toBeDefined())
  fireEvent.change(input, { target: { value: 'new' } })
  expect(await screen.findByText('new@example.test')).toBeTruthy()
  await act(async () => resolveOld?.({ items: [{ id: 'old', email: 'old@example.test', status: 'active' }], nextCursor: null }))
  expect(screen.queryByText('old@example.test')).toBeNull()
  expect(screen.getByText('new@example.test')).toBeTruthy()
})

it('creates an invitation for the selected tenant with a non-owner role', async () => {
  const mockApi = vi.fn(async (path: string, _options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' }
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
  expect(within(table).getByRole('row', { name: /alex@example.test Active/ })).toBeTruthy()
  expect(within(table).queryByRole('columnheader', { name: 'Name' })).toBeNull()
  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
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
  expect(await screen.findByText(/invitation queued/i)).toBeTruthy()
  expect(screen.queryByRole('tab', { name: 'Invitations' })).toBeNull()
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
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Manager' } as T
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

  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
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
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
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
  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
  fireEvent.change(await screen.findByRole('textbox', { name: /Email/ }), { target: { value: 'member@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: /Role/ }))
  fireEvent.click(screen.getByRole('option', { name: 'User' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  expect(await screen.findByText(/Invitations are unavailable or your access has changed/)).toBeTruthy()
})

it('does not offer invitations when the server says they are disabled', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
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
  expect(screen.getByRole('row', { name: /member@example.test Active/ })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Send invitation' })).toBeNull()
})

it.each(['request failed', 'invalid response'])('reports a capability check %s without offering a misleading invitation form', async (failure) => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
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
