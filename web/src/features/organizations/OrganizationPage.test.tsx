// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import axe from 'axe-core'
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { OrganizationPage } from './OrganizationPage'
import { OrganizationNavigation } from './OrganizationNavigation'

afterEach(cleanup)

it('shows one retryable rate-limit error when permissions fail in the sidebar and page', async () => {
  const limited = new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
  let blocked = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (blocked) throw limited
    if (path === '/roles') return [{ code: 'Owner', permissions: ['user.read'] }] as T
    if (path.startsWith('/users?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=members']}>
    <OrganizationNavigation api={api} subject="user" organizationId="org" />
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText('Too many requests. Please wait before trying again.')).toBeTruthy()
  expect(screen.getAllByRole('alert')).toHaveLength(1)
  blocked = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByText('No members are available to display.')).toBeTruthy()
})

it('combines simultaneous member and capability rate-limit errors', async () => {
  const limited = new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
  let blocked = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/roles') return [{ code: 'Owner', permissions: ['user.read', 'invitation.read'] }] as T
    if (blocked) throw limited
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    if (path.startsWith('/users?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=members']}>
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText('Too many requests. Please wait before trying again.')).toBeTruthy()
  await waitFor(() => expect(client.getQueryState(['capabilities', 'user'])?.status).toBe('error'))
  expect(screen.getAllByRole('alert')).toHaveLength(1)
  blocked = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByText('No members are available to display.')).toBeTruthy()
  expect(screen.getByRole('tab', { name: 'Invitations' })).toBeTruthy()
})

it('retains a distinct capability error when member reads are rate limited', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/roles') return [{ code: 'Owner', permissions: ['user.read', 'invitation.read'] }] as T
    if (path === '/capabilities') throw new Error('Capabilities unavailable')
    if (path.startsWith('/users?')) throw new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=members']}>
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText('Too many requests. Please wait before trying again.')).toBeTruthy()
  expect(await screen.findByText(/Could not check whether invitations are available/)).toBeTruthy()
  expect(screen.getAllByRole('alert')).toHaveLength(2)
})

it('retries both membership and capability requests after a shared cooldown', async () => {
  const limited = new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
  let blocked = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/roles') return [{ code: 'Owner', permissions: ['user.read', 'membership.read', 'invitation.read'] }] as T
    if (path.startsWith('/users?')) return { items: [{ id: 'member', email: 'member@example.test', status: 'active' }], nextCursor: null } as T
    if (path === '/capabilities' || path.startsWith('/memberships?')) {
      if (blocked) throw limited
      return (path === '/capabilities' ? { invitationsEnabled: true } :
        { items: [{ id: 'membership', userId: 'member', role: 'Owner', isActive: true }], nextCursor: null }) as T
    }
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=members']}>
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  await waitFor(() => expect(client.getQueryState(['memberships', 'user', 'org', ['member']])?.status).toBe('error'))
  expect(screen.getAllByRole('alert')).toHaveLength(1)
  blocked = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  await waitFor(() => expect(client.getQueryState(['memberships', 'user', 'org', ['member']])?.status).toBe('success'))
  expect(await screen.findByRole('tab', { name: 'Invitations' })).toBeTruthy()
})

it('waits for permissions before rendering a requested section', async () => {
  let resolveRoles: ((roles: unknown) => void) | undefined
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/roles') return await new Promise<unknown>((resolve) => { resolveRoles = resolve }) as T
    if (path === '/organizations/org') return { id: 'org', name: 'Example', version: 1 } as T
    if (path.startsWith('/users?')) return { items: [], nextCursor: null } as T
    if (path === '/capabilities') return { invitationsEnabled: false } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=settings']}>
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  await waitFor(() => expect(resolveRoles).toBeDefined())
  expect(screen.getByRole('progressbar', { name: 'Loading organization permissions' })).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Members' })).toBeNull()
  await act(async () => resolveRoles?.([{ code: 'Owner', permissions: ['organization.write'] }]))
  expect(await screen.findByRole('heading', { name: 'General', level: 1 })).toBeTruthy()
})

it('opens linked settings and restores the selected section with browser history', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/organizations/org') return { id: 'org', name: 'Example', version: 1 } as T
    if (path.startsWith('/users?')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [{ code: 'Owner', permissions: ['organization.write', 'audit.read'] }] as T
    if (path === '/capabilities') return { invitationsEnabled: false } as T
    if (path.startsWith('/audit-records?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  function Back() {
    const navigate = useNavigate()
    return <button onClick={() => void navigate(-1)}>Browser back</button>
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=settings']}>
    <Back /><OrganizationNavigation api={api} subject="user" organizationId="org" />
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByRole('heading', { name: 'Organization details' })).toBeTruthy()
  expect(screen.getByRole('heading', { name: 'General', level: 1 })).toBeTruthy()
  expect(screen.queryByRole('tablist', { name: 'Organization sections' })).toBeNull()
  fireEvent.click(await screen.findByRole('link', { name: 'Activity' }))
  expect(await screen.findByRole('region', { name: 'Audit history' })).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Audit history' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Browser back' }))
  expect(await screen.findByRole('heading', { name: 'Organization details' })).toBeTruthy()
})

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
      { id: 'member-membership', userId: 'member', role: 'Member', isActive: true, version: 2 },
    ], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['user.read', 'membership.read', 'membership.write', 'user.delete', 'invitation.read', 'invitation.write', 'organization.write', 'audit.read'] },
      { id: 'member', code: 'Member', permissions: [] },
    ] as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    if (path.startsWith('/invitations?') || path.startsWith('/audit-records?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { baseElement } = render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage']}>
    <OrganizationNavigation api={api} subject="test-subject" organizationId="org" />
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="test-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  const remove = await screen.findByRole('button', { name: 'Remove member@example.test' }, { timeout: 3000 })
  expect(screen.queryByRole('button', { name: 'Leave organization' })).toBeNull()
  expect(screen.getByRole('group', { name: 'Current organization: Example' })).toBeTruthy()
  expect(within(screen.getByRole('heading', { name: 'Members', level: 1 }).parentElement!).queryByText('Example')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Copy organization ID org' })).toBeNull()
  expect(within(screen.getByRole('row', { name: /member@example.test/ })).getByRole('button', { name: 'Remove member@example.test' })).toBe(remove)
  expect(screen.getAllByText('member@example.test')).toHaveLength(1)
  expect(screen.queryByRole('button', { name: 'Remove owner@example.test' })).toBeNull()
  const invite = screen.getByRole('button', { name: 'Invite user' })
  expect(invite.classList.contains('MuiButton-contained')).toBe(true)
  expect(screen.getByRole('tab', { name: 'Members' }).getAttribute('aria-selected')).toBe('true')
  expect(screen.queryByRole('link', { name: 'Invitations' })).toBeNull()
  expect(screen.queryByText('Your role: Owner')).toBeNull()
  expect(within(screen.getByRole('row', { name: /member@example.test/ })).getByText('Member').closest('.MuiChip-outlined')).toBeTruthy()
  const axeOptions = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(remove)
  expect(within(screen.getByRole('dialog')).getByText(/account and other memberships are not deleted/)).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
  fireEvent.click(await screen.findByRole('tab', { name: 'Invitations' }))
  expect(await screen.findByRole('button', { name: 'History' })).toBeTruthy()
  expect(screen.getByRole('tab', { name: 'Invitations' }).getAttribute('aria-selected')).toBe('true')
  expect(screen.getByRole('heading', { name: 'Members', level: 1 })).toBeTruthy()
  expect(within(screen.getByRole('heading', { name: 'Members', level: 1 }).parentElement!).queryByText('Example')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Copy organization ID org' })).toBeNull()
  expect(screen.getByRole('button', { name: 'Invite user' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Members' }).getAttribute('aria-current')).toBe('page')
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(screen.getByRole('link', { name: 'General' }))
  expect(await screen.findByRole('heading', { name: 'Organization details' })).toBeTruthy()
  const generalHeader = screen.getByRole('heading', { name: 'General', level: 1 }).parentElement!
  expect(within(generalHeader).getByText('Example')).toBeTruthy()
  expect(within(generalHeader).getByRole('button', { name: 'Copy organization ID org' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Invite user' })).toBeNull()
  fireEvent.click(await screen.findByRole('button', { name: 'Transfer ownership' }))
  expect(await screen.findByRole('dialog', { name: 'Transfer ownership' })).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
  fireEvent.click(await screen.findByRole('link', { name: 'Activity' }))
  expect(await screen.findByRole('region', { name: 'Audit history' })).toBeTruthy()
  expect(within(screen.getByRole('heading', { name: 'Activity', level: 1 }).parentElement!).queryByText('Example')).toBeNull()
  expect(screen.queryByRole('button', { name: 'Copy organization ID org' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Invite user' })).toBeNull()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
  fireEvent.click(screen.getByRole('link', { name: 'Members' }))
  fireEvent.click(screen.getByRole('button', { name: 'Invite user' }))
  const inviteDialog = await screen.findByRole('dialog', { name: 'Invite a user' })
  expect(within(inviteDialog).getByRole('combobox', { name: 'Role' }).getAttribute('aria-describedby')).toBe('invitation-role-help')
  expect(within(inviteDialog).getByText(/Can access the organization/)).toBeTruthy()
  expect((await axe.run(baseElement, axeOptions)).violations).toEqual([])
}, 10000)

it('lets an admin remove their own membership and return to organizations', async () => {
  const permissions = ['membership.read', 'user.read', 'user.delete']
  const mockApi = vi.fn(async (path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', membershipId: 'own-membership', role: 'Admin' }
    if (path === '/roles') return [{ code: 'Admin', permissions }]
    if (path.startsWith('/users?')) return { items: [{ id: 'me', email: 'me@example.test', status: 'active' }], nextCursor: null }
    if (path.startsWith('/memberships?')) return { items: [{ id: 'own-membership', userId: 'me', role: 'Admin', isActive: true, version: 3 }], nextCursor: null }
    if (path === '/memberships/own-membership' && options?.method === 'DELETE') return undefined
    throw new Error(`Unexpected request: ${path}`)
  })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  client.setQueryData(['organizations', 'subject', 'list', '', null], { items: [{ id: 'org' }], nextCursor: null })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage']}>
    <Routes>
      <Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="subject" />} />
      <Route path="/" element={<p>Organizations list</p>} />
    </Routes>
  </MemoryRouter></QueryClientProvider>)

  expect(screen.queryByRole('button', { name: 'Leave organization' })).toBeNull()
  fireEvent.click(await screen.findByRole('button', { name: 'Remove me@example.test' }))
  let dialog = screen.getByRole('dialog', { name: 'Remove yourself?' })
  expect(within(dialog).getByText(/Your account and other organization memberships will remain/)).toBeTruthy()
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
  expect(mockApi).not.toHaveBeenCalledWith('/memberships/own-membership', expect.anything())
  fireEvent.click(await screen.findByRole('button', { name: 'Remove me@example.test' }))
  dialog = screen.getByRole('dialog', { name: 'Remove yourself?' })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Remove myself' }))
  expect(await screen.findByText('Organizations list')).toBeTruthy()
  expect(mockApi).toHaveBeenCalledWith('/memberships/own-membership', {
    method: 'DELETE', tenantId: 'org', expectedVersion: 3, body: undefined,
  })
  expect(client.getQueryData(['organizations', 'subject', 'list', '', null])).toBeUndefined()
})

it('does not offer self-removal to the owner', async () => {
  const role = 'Owner'
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', membershipId: 'own', role } as T
    if (path === '/roles') return [{ code: role, permissions: ['user.read', 'membership.read', 'user.delete'] }] as T
    if (path.startsWith('/users?')) return { items: [{ id: 'me', email: 'me@example.test', status: 'active' }], nextCursor: null } as T
    if (path.startsWith('/memberships?')) return { items: [{ id: 'own', userId: 'me', role, isActive: true, version: 2 }], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={['/organizations/org/manage']}>
      <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="subject" />} /></Routes>
    </MemoryRouter>
  </QueryClientProvider>)
  expect(await screen.findByText(role, { selector: 'span' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Leave organization' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Remove me@example.test' })).toBeNull()
})

it('reports a stale version when an admin removes their own membership', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', membershipId: 'own', role: 'Admin' } as T
    if (path === '/roles') return [{ code: 'Admin', permissions: ['user.read', 'membership.read', 'user.delete'] }] as T
    if (path.startsWith('/users?')) return { items: [{ id: 'me', email: 'me@example.test', status: 'active' }], nextCursor: null } as T
    if (path.startsWith('/memberships?')) return { items: [{ id: 'own', userId: 'me', role: 'Admin', isActive: true, version: 2 }], nextCursor: null } as T
    if (path === '/memberships/own') throw new ApiError(412, 'urn:identity:errors:precondition-failed', 'Version changed')
    throw new Error(`Unexpected request: ${path}`)
  }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={['/organizations/org/manage']}>
      <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="subject" />} /></Routes>
    </MemoryRouter>
  </QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Remove me@example.test' }))
  fireEvent.click(within(screen.getByRole('dialog', { name: 'Remove yourself?' })).getByRole('button', { name: 'Remove myself' }))
  expect(await screen.findByText(/information has changed/i)).toBeTruthy()
})

it('opens a linked invitations tab and restores tab selection with browser history', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path === '/roles') return [{ code: 'Owner', permissions: ['user.read', 'invitation.read'] }] as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    if (path.startsWith('/users?') || path.startsWith('/invitations?')) return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  function Back() {
    const navigate = useNavigate()
    return <button onClick={() => void navigate(-1)}>Browser back</button>
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=invitations']}>
    <Back /><OrganizationNavigation api={api} subject="user" organizationId="org" />
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect((await screen.findByRole('tab', { name: 'Invitations' })).getAttribute('aria-selected')).toBe('true')
  expect(screen.getByRole('tabpanel', { name: 'Invitations' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Members' }).getAttribute('aria-current')).toBe('page')
  fireEvent.click(screen.getByRole('tab', { name: 'Members' }))
  expect(screen.getByRole('tab', { name: 'Members' }).getAttribute('aria-selected')).toBe('true')
  fireEvent.click(screen.getByRole('button', { name: 'Browser back' }))
  expect((await screen.findByRole('tab', { name: 'Invitations' })).getAttribute('aria-selected')).toBe('true')
})

it('redirects members away from the directory without requesting users', async () => {
  const request = vi.fn()
  const api: ApiRequest = async <T,>(path: string) => {
    request(path)
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Member' } as T
    if (path === '/roles') return [{ code: 'Member', permissions: ['organization.read'] }] as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=invitations']}>
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject="user" />} />
      <Route path="/organizations/:organizationId" element={<p>Organization home</p>} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText('Organization home')).toBeTruthy()
  expect(request.mock.calls.some(([path]) => path.startsWith('/users'))).toBe(false)
})

it('searches and pages members on the server', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Admin' }
    if (path.startsWith('/users')) return path.includes('cursor=next')
      ? { items: [{ id: 'second', email: 'second@example.test', status: 'active' }], nextCursor: null }
      : { items: [{ id: 'first', email: 'first@example.test', status: 'active' }], nextCursor: 'next' }
    if (path === '/roles') return [{ id: 'admin', code: 'Admin', permissions: ['user.read'] }]
    throw new Error(`Unexpected request: ${path}`)
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org']}>
    <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={mockApi as ApiRequest} subject="test-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  expect(await screen.findByText('first@example.test')).toBeTruthy()
  expect(screen.queryByText('Your role: Member')).toBeNull()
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
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Admin' } as T
    if (path === '/roles') return [{ id: 'admin', code: 'Admin', permissions: ['user.read'] }] as T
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
  const searchField = input.closest<HTMLElement>('.MuiFormControl-root')!
  fireEvent.change(input, { target: { value: 'old' } })
  await waitFor(() => expect(resolveOld).toBeDefined())
  expect(within(searchField).getByRole('status').textContent).toBe('Loading members')
  expect(searchField.querySelector('.MuiCircularProgress-root')).toBeTruthy()
  expect(searchField.querySelector('[data-testid="SearchOutlinedIcon"]')).toBeNull()
  fireEvent.change(input, { target: { value: 'new' } })
  expect(await screen.findByText('new@example.test')).toBeTruthy()
  await waitFor(() => expect(within(searchField).getByRole('status').textContent).toBe(''))
  expect(searchField.querySelector('[data-testid="SearchOutlinedIcon"]')).toBeTruthy()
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
      { id: 'member', code: 'Member', permissions: ['user.read'] },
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
  expect(screen.queryByRole('option', { name: 'Read only' })).toBeNull()
  fireEvent.click(screen.getByRole('option', { name: 'Member' }))
  expect(screen.getByText(/Can access the organization/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/invitations', expect.objectContaining({
    method: 'POST',
    tenantId: 'org',
    idempotencyKey: expect.any(String),
    body: expect.objectContaining({ email: 'member@example.test', roleId: 'member', expiresAt: expect.any(String) }),
  })))
  expect(await screen.findByText(/invitation queued/i)).toBeTruthy()
  expect(screen.queryByRole('tab', { name: 'Invitations' })).toBeNull()
})

it('only offers delegable invitation roles and disables a selection when grants change', async () => {
  const admin = { id: 'admin', code: 'Admin', permissions: ['invitation.write', 'user.read'] }
  const roles = [
    { id: 'owner', code: 'Owner', permissions: [] },
    admin,
    { id: 'member', code: 'Member', permissions: ['user.read'] },
  ]
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Admin' } as T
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
  expect(screen.getByRole('option', { name: 'Admin' })).toBeTruthy()
  expect(screen.queryByRole('option', { name: 'Manager' })).toBeNull()
  fireEvent.click(screen.getByRole('option', { name: 'Member' }))
  expect(screen.getByRole('button', { name: 'Send invitation' }).hasAttribute('disabled')).toBe(false)

  act(() => client.setQueryData(['roles', 'test-subject', 'org'], roles.map((role) =>
    role.id === 'admin' ? { ...role, permissions: ['invitation.write', 'user.read'] } :
      role.id === 'member' ? { ...role, permissions: ['user.read', 'membership.read'] } : role)))
  await waitFor(() => expect(screen.getByRole('button', { name: 'Send invitation' }).hasAttribute('disabled')).toBe(true))
})

it('explains when invitation creation is unavailable', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['user.read', 'invitation.write'] },
      { id: 'member', code: 'Member', permissions: [] },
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
  fireEvent.click(screen.getByRole('option', { name: 'Member' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  expect(await screen.findByText(/Invitations are unavailable or your access has changed/)).toBeTruthy()
})

it('clears a previous invitation error when reopening and preserves a safe retry', async () => {
  let attempts = 0
  const mockApi = vi.fn(async (path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' }
    if (path.startsWith('/users')) return { items: [], nextCursor: null }
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['user.read', 'invitation.write'] },
      { id: 'member', code: 'Member', permissions: [] },
    ]
    if (path === '/capabilities') return { invitationsEnabled: true }
    if (path === '/invitations' && options?.method === 'POST') {
      if (++attempts === 1) throw new ApiError(409, undefined, 'Invitation already pending')
      return {}
    }
    throw new Error(`Unexpected request: ${path}`)
  })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org']}>
    <Routes><Route path="/organizations/:organizationId" element={<OrganizationPage api={api} subject="retry-subject" />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Email' }), { target: { value: 'retry@example.test' } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Role' }))
  fireEvent.click(screen.getByRole('option', { name: 'Member' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  expect(await screen.findByText('Invitation already pending')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
  expect(screen.queryByText('Invitation already pending')).toBeNull()
  expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Email' }).value).toBe('retry@example.test')
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  expect(await screen.findByText(/invitation queued/i)).toBeTruthy()
  const requests = mockApi.mock.calls.filter(([path]) => path === '/invitations')
  expect(requests).toHaveLength(2)
  expect(requests[1][1]?.idempotencyKey).toBe(requests[0][1]?.idempotencyKey)
  expect(requests[1][1]?.body).toEqual(requests[0][1]?.body)
})

it.each(['completed', 'pending'] as const)('does not retain an invitation confirmation after navigation when %s', async (timing) => {
  let finish: (() => void) | undefined
  let navigate: ReturnType<typeof useNavigate>
  function NavigationControl() {
    navigate = useNavigate()
    return null
  }
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path.startsWith('/users')) return { items: [], nextCursor: null } as T
    if (path === '/roles') return [
      { id: 'owner', code: 'Owner', permissions: ['user.read', 'invitation.write', 'organization.write'] },
      { id: 'member', code: 'Member', permissions: [] },
    ] as T
    if (path === '/capabilities') return { invitationsEnabled: true } as T
    if (path === '/organizations/org') return { id: 'org', name: 'Example', version: 1 } as T
    if (path === '/invitations' && options?.method === 'POST') {
      if (timing === 'pending') await new Promise<void>(resolve => { finish = resolve })
      return {} as T
    }
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/organizations/org/manage?section=members']}>
    <NavigationControl />
    <Routes><Route path="/organizations/:organizationId/manage" element={<OrganizationPage api={api} subject={`navigation-${timing}`} />} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  fireEvent.click(await screen.findByRole('button', { name: 'Invite user' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Email' }), { target: { value: `${timing}@example.test` } })
  fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Role' }))
  fireEvent.click(screen.getByRole('option', { name: 'Member' }))
  fireEvent.click(screen.getByRole('button', { name: 'Send invitation' }))
  if (timing === 'completed') expect(await screen.findByText(/invitation queued/i)).toBeTruthy()
  else await waitFor(() => expect(finish).toBeDefined())

  act(() => navigate('/organizations/org/manage?section=settings'))
  if (timing === 'pending') await act(async () => { finish!() })
  expect(screen.queryByText(/invitation queued/i)).toBeNull()
  act(() => navigate(-1))
  expect(await screen.findByRole('button', { name: 'Invite user' })).toBeTruthy()
  expect(screen.queryByText(/invitation queued/i)).toBeNull()
})

it('does not offer invitations when the server says they are disabled', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me/organizations/org') return { id: 'org', name: 'Example', role: 'Owner' } as T
    if (path.startsWith('/users')) return { items: [{ id: 'member', displayName: 'member@example.test', email: 'member@example.test', status: 'active' }], nextCursor: null } as T
    if (path === '/roles') return [{ id: 'owner', code: 'Owner', permissions: ['user.read', 'invitation.write'] }] as T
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
    if (path === '/roles') return [{ id: 'owner', code: 'Owner', permissions: ['user.read', 'invitation.write'] }] as T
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
