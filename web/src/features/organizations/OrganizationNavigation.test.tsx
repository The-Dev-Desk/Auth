// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { getContrastRatio } from '@mui/material/styles'
import axe from 'axe-core'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import type { ApiRequest } from '../../shared/api'
import { AppearanceProvider } from '../../app/AppearanceProvider'
import { OrganizationHome } from './OrganizationHome'
import { AccountNavigation, OrganizationNavigation } from './OrganizationNavigation'
import { Organizations } from './Organizations'

afterEach(() => {
  cleanup()
  sessionStorage.clear()
  localStorage.removeItem('identity.appearance')
})

it.each(['light', 'dark'])('uses readable dashboard colors in %s mode', async (appearance) => {
  localStorage.setItem('identity.appearance', appearance)
  renderWithRouter(<AppearanceProvider><Routes>
    <Route path="/organizations/:organizationId" element={<OrganizationHome api={navigationApi('Member')} subject="user" />} />
  </Routes></AppearanceProvider>, '/organizations/one')
  const card = await screen.findByRole('region', { name: 'Organization members' })
  expect(await screen.findByText('12')).toBeTruthy()
  const styles = getComputedStyle(card)
  expect(getContrastRatio(styles.backgroundColor, styles.color)).toBeGreaterThanOrEqual(4.5)
})

function renderWithRouter(children: React.ReactNode, path = '/') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[path]}>{children}</MemoryRouter></QueryClientProvider>)
}

function navigationApi(role: string): ApiRequest {
  return async <T,>(path: string) => {
    if (path === '/roles') return [{ code: role, permissions: role === 'Member' ? ['organization.read'] : ['user.read', 'organization.write', 'invitation.read', 'audit.read'] }] as T
    if (path === '/organizations/one/member-count') return { memberCount: 12 } as T
    return { id: 'one', name: 'First', role } as T
  }
}

it.each(['Owner', 'Admin', 'Member'])('welcomes %s without a management shortcut', async (role) => {
  const api = navigationApi(role)
  renderWithRouter(<Routes><Route path="/organizations/:organizationId" element={<OrganizationHome api={api} subject="user" />} /></Routes>, '/organizations/one')

  expect(await screen.findByRole('heading', { name: 'Welcome to First' })).toBeTruthy()
  expect(screen.getByText(`Your role: ${role}`)).toBeTruthy()
  expect(await screen.findByText('12')).toBeTruthy()
  expect(screen.getByRole('region', { name: 'Organization members' })).toBeTruthy()
  expect(screen.queryByText(/Your organization on/)).toBeNull()
  expect(screen.queryByRole('link', { name: 'Manage organization' })).toBeNull()
})

it('reports a member count failure and allows retrying', async () => {
  let unavailable = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/organizations/one/member-count') {
      if (unavailable) throw new Error('Count unavailable')
      return { memberCount: 2 } as T
    }
    return { id: 'one', name: 'First', role: 'Member' } as T
  }
  renderWithRouter(<Routes><Route path="/organizations/:organizationId" element={<OrganizationHome api={api} subject="user" />} /></Routes>, '/organizations/one')
  expect(await screen.findByRole('alert')).toBeTruthy()
  unavailable = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByText('2')).toBeTruthy()
})

it.each([['Owner', true], ['Admin', true], ['Member', false]])(
  'provides collapsible navigation for %s with permitted settings',
  async (role, canManage) => {
    const api = navigationApi(role)
    renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one')

    expect(await screen.findByRole('link', { name: 'Home' })).toBeTruthy()
    if (canManage) expect(await screen.findByRole('link', { name: 'General' })).toBeTruthy()
    else {
      await waitFor(() => expect(screen.queryByRole('link', { name: 'General' })).toBeNull())
      expect(screen.queryByRole('link', { name: 'Invitations' })).toBeNull()
      expect(screen.queryByRole('link', { name: 'Activity' })).toBeNull()
    }
    if (canManage) expect(screen.getByRole('link', { name: 'Members' })).toBeTruthy()
    else expect(screen.queryByRole('link', { name: 'Members' })).toBeNull()
    const navigation = screen.getByRole('navigation', { name: 'Organization navigation' })
    expect(navigation.lastElementChild?.contains(screen.getByRole('button', { name: 'Collapse navigation' }))).toBe(true)
    const organizationHeading = screen.getByRole('group', { name: 'Current organization: First' })
    expect(organizationHeading.querySelector('.MuiAvatar-root')?.textContent).toBe('FI')
    expect(organizationHeading.querySelector('a, button')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
    expect(screen.getByRole('link', { name: 'Home' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Expand navigation' })).toBeTruthy()
    expect(screen.getByRole('group', { name: 'Current organization: First' })).toBeTruthy()
  },
)

it('keeps expanded and collapsed organization navigation accessible', async () => {
  const api = navigationApi('Owner')
  const { baseElement } = renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one')
  await screen.findByRole('link', { name: 'Home' })
  const options = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, options)).violations).toEqual([])
  fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
  expect((await axe.run(baseElement, options)).violations).toEqual([])
})

it('keeps initials when filtering would remove the entire organization name', async () => {
  const api: ApiRequest = async <T,>(path: string) => path === '/roles'
    ? [{ code: 'Owner', permissions: [] }] as T : { id: 'one', name: 'The LLC', role: 'Owner' } as T
  renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one')
  const organization = await screen.findByRole('group', { name: 'Current organization: The LLC' })
  expect(organization.querySelector('.MuiAvatar-root')?.textContent).toBe('TL')
})

it.each([
  ['/organizations/one/manage', 'Members'],
  ['/organizations/one/manage?section=settings', 'General'],
  ['/organizations/one/manage?section=invitations', 'Members'],
  ['/organizations/one/manage?section=activity', 'Activity'],
])('marks the correct organization section for %s', async (path, selected) => {
  const api = navigationApi('Owner')
  renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, path)
  expect((await screen.findByRole('link', { name: selected })).getAttribute('aria-current')).toBe('page')
  expect(screen.getByRole('link', { name: selected }).classList.contains('Mui-selected')).toBe(true)
  const other = selected === 'Members' ? 'General' : 'Members'
  expect((await screen.findByRole('link', { name: other })).getAttribute('aria-current')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
  expect(screen.getByRole('link', { name: selected }).classList.contains('Mui-selected')).toBe(true)
})

it('uses actual permissions and can retry a failed navigation lookup', async () => {
  let rolesFailed = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/roles') {
      if (rolesFailed) throw new Error('Roles unavailable')
      return [{ code: 'Custom', permissions: ['audit.read'] }] as T
    }
    return { id: 'one', name: 'First', role: 'Custom' } as T
  }
  renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one/manage?section=activity')
  expect(await screen.findByRole('alert')).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'General' })).toBeNull()
  rolesFailed = false
  fireEvent.click(screen.getByRole('button', { name: 'Retry loading organization navigation' }))
  expect((await screen.findByRole('link', { name: 'Activity' })).getAttribute('aria-current')).toBe('page')
  expect(screen.queryByRole('link', { name: 'General' })).toBeNull()
  expect(screen.queryByRole('link', { name: 'Invitations' })).toBeNull()
})

it('provides accessible account-wide navigation with subscriptions below organizations', async () => {
  const { baseElement } = renderWithRouter(<AccountNavigation />)
  expect(screen.getByRole('navigation', { name: 'Account navigation' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Organizations' }).getAttribute('href')).toBe('/')
  expect(screen.getByRole('link', { name: 'Organizations' }).classList.contains('Mui-selected')).toBe(true)
  expect(screen.getByRole('navigation', { name: 'Account navigation' }).lastElementChild?.contains(
    screen.getByRole('button', { name: 'Collapse navigation' }))).toBe(true)
  expect(screen.queryByRole('button', { name: 'Account settings' })).toBeNull()
  expect(screen.getByRole('link', { name: 'Subscriptions' }).getAttribute('href')).toBe('/subscriptions')
  expect([...screen.getByRole('navigation', { name: 'Account navigation' }).querySelectorAll('a')].map((link) => link.getAttribute('aria-label')))
    .toEqual(['Organizations', 'Subscriptions'])
  const options = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, options)).violations).toEqual([])
  fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
  expect(screen.getByRole('link', { name: 'Organizations' }).classList.contains('Mui-selected')).toBe(true)
  expect((await axe.run(baseElement, options)).violations).toEqual([])
})

it('selects subscriptions in account navigation', () => {
  renderWithRouter(<AccountNavigation />, '/subscriptions')
  expect(screen.getByRole('link', { name: 'Subscriptions' }).getAttribute('aria-current')).toBe('page')
  expect(screen.getByRole('link', { name: 'Organizations' }).getAttribute('aria-current')).toBeNull()
})

it.each([null, 'next-page'])('shows the organization list even when the first page contains one organization', async (nextCursor) => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: 'one', name: 'First', role: 'User' }], nextCursor } as T
  }
  renderWithRouter(<Routes>
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified />} />
    <Route path="/organizations/:organizationId" element={<span>Organization home</span>} />
  </Routes>)

  expect(await screen.findByText('First')).toBeTruthy()
  expect(screen.queryByText('Organization home')).toBeNull()
})

it('keeps the final page of a multi-page organization list visible', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    if (path.includes('cursor=next')) return { items: [{ id: 'last', name: 'Last', role: 'User' }], nextCursor: null } as T
    return { items: [{ id: 'first', name: 'First', role: 'User' }], nextCursor: 'next' } as T
  }
  renderWithRouter(<Routes>
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified />} />
    <Route path="/organizations/:organizationId" element={<span>Organization home</span>} />
  </Routes>)

  fireEvent.click(await screen.findByRole('button', { name: 'Next organizations' }))
  expect(await screen.findByText('Last')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Previous organizations' })).toBeTruthy()
  expect(screen.queryByText('Organization home')).toBeNull()
})

it('does not auto-select stale results while a search is pending', async () => {
  let resolveFirst: ((value: PageResult) => void) | undefined
  type PageResult = { items: { id: string; name: string; role: string }[]; nextCursor: string | null }
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    if (path.includes('search=match')) return { items: [{ id: 'match', name: 'Matching', role: 'User' }], nextCursor: null } as T
    return await new Promise<PageResult>((resolve) => { resolveFirst = resolve }) as T
  }
  renderWithRouter(<Routes>
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified />} />
    <Route path="/organizations/:organizationId" element={<span>Organization home</span>} />
  </Routes>)

  const search = await screen.findByRole('textbox', { name: 'Search organizations by name or ID' })
  await waitFor(() => expect(resolveFirst).toBeDefined())
  fireEvent.change(search, { target: { value: 'match' } })
  await act(async () => { resolveFirst?.({ items: [{ id: 'one', name: 'First', role: 'User' }], nextCursor: null }) })
  expect(await screen.findByText('Matching')).toBeTruthy()
  expect(screen.queryByText('Organization home')).toBeNull()
})

it.each([
  true,
  false,
])('allows organization creation regardless of ownership (%s)', async (ownsOrganization) => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user', ownsOrganization } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: 'one', name: 'First', role: 'User' }], nextCursor: null } as T
  }
  renderWithRouter(<Organizations api={api} subject="user" emailVerified />)
  await screen.findByText('First')
  expect(screen.getByRole('button', { name: 'Create organization' })).toBeTruthy()
})

it('allows a member to create their own organization from the creation entry', async () => {
  let created = false
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me') return { id: 'user', ownsOrganization: false } as T
    if (path === '/organization-creation-attempt') return { attempt: options?.method === 'POST'
      ? { key: 'attempt', organizationName: 'New', onboarding: false, organizationId: null } : null, started: true } as T
    if (path === '/organizations' && options?.method === 'POST') {
      created = true
      return { organizationId: 'new-org' } as T
    }
    return { items: [], nextCursor: null } as T
  }
  renderWithRouter(<Routes>
    <Route path="/create-organization" element={<Organizations api={api} subject="user" emailVerified createRequested />} />
    <Route path="/organizations/:organizationId" element={<span>New organization</span>} />
  </Routes>, '/create-organization')
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'New' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText('New organization')).toBeTruthy()
  expect(created).toBe(true)
})

it('offers a way to reconcile a previous creation on another device', async () => {
  const api: ApiRequest = async <T,>() => ({ id: 'user', ownsOrganization: true } as T)
  renderWithRouter(<Routes>
    <Route path="/create-organization" element={<Organizations api={api} subject="user" emailVerified createRequested />} />
    <Route path="/" element={<span>Organization selector</span>} />
  </Routes>, '/create-organization')

  fireEvent.click(await screen.findByRole('link', { name: 'Check your organizations' }))
  expect(await screen.findByText('Organization selector')).toBeTruthy()
})

it('resumes an unfinished onboarding attempt from another device using its original key', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    if (path === '/organization-creation-attempt') return { attempt: {
      key: 'organization-attempt.original', organizationName: 'First', description: 'Shared work', onboarding: true,
      expiresAt: '2099-01-01T00:00:00Z', organizationId: null,
    } } as T
    if (path === '/onboarding/organizations') return { organizationId: 'new-org' } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  renderWithRouter(<Routes>
    <Route path="/create-organization" element={<Organizations api={api} subject="user" emailVerified createRequested />} />
    <Route path="/organizations/:organizationId" element={<span>New organization</span>} />
  </Routes>, '/create-organization')

  fireEvent.click(await screen.findByRole('button', { name: 'Resume setup' }))
  expect(await screen.findByText('New organization')).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/onboarding/organizations', expect.objectContaining({
    idempotencyKey: 'organization-attempt.original', body: { organizationName: 'First', description: 'Shared work' },
  }))
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt', expect.objectContaining({ method: 'POST' }))
})

it('opens the new organization form without a completed-attempt notice', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    if (path === '/organization-creation-attempt') return { attempt: {
      key: 'organization-attempt.original', organizationName: 'First', onboarding: false,
      expiresAt: '2099-01-01T00:00:00Z', organizationId: 'existing',
    } } as T
    if (path.startsWith('/organization-creation-attempt/') && options?.method === 'DELETE') return undefined as T
    throw new Error(`Unexpected request: ${path}`)
  }
  renderWithRouter(<Organizations api={api} subject="user" emailVerified createRequested />)
  expect(await screen.findByRole('textbox', { name: 'Organization name' })).toBeTruthy()
  expect(screen.queryByText(/You recently created/)).toBeNull()
  expect(screen.queryByRole('link', { name: 'Open organization' })).toBeNull()
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt/organization-attempt.original?completed=true', expect.anything())
  expect(calls).not.toHaveBeenCalledWith('/organizations', expect.anything())
})

it('asks for review when another device starts an attempt with the same name', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    if (path === '/organization-creation-attempt') return { attempt: options?.method === 'POST' ? {
      key: 'organization-attempt.other', organizationName: 'First', onboarding: false,
      expiresAt: '2099-01-01T00:00:00Z', organizationId: null,
    } : null, started: false } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  renderWithRouter(<Organizations api={api} subject="user" emailVerified createRequested />)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'First' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByRole('button', { name: 'Resume setup' })).toBeTruthy()
  expect(calls).not.toHaveBeenCalledWith('/organizations', expect.anything())
})

it('does not create another organization when a concurrent attempt is already completed', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    if (path === '/organization-creation-attempt') return options?.method === 'POST'
      ? { started: false, attempt: { key: 'other', organizationName: 'First', onboarding: false, organizationId: 'existing' } } as T
      : { attempt: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  renderWithRouter(<Organizations api={api} subject="user" emailVerified createRequested />)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'First' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/An organization named First was already created/)).toBeTruthy()
  expect(screen.getByRole('checkbox', { name: 'Create a separate organization with this name' })).toBeTruthy()
  expect((screen.getByRole('button', { name: 'Create organization' }) as HTMLButtonElement).disabled).toBe(true)
  expect(calls).not.toHaveBeenCalledWith('/organizations', expect.anything())
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt/other?completed=true', expect.anything())
})

it('does not offer a new creation when recovery cannot be checked', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    throw new Error('Recovery unavailable')
  }
  renderWithRouter(<Organizations api={api} subject="user" emailVerified createRequested />)
  expect(await screen.findByText('Recovery unavailable')).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Create organization' })).toBeNull()
  expect(screen.queryByRole('textbox', { name: 'Organization name' })).toBeNull()
})
