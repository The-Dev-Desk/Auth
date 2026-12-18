// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import axe from 'axe-core'
import { MemoryRouter, Route, Routes, useParams } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import type { ApiRequest } from '../../shared/api'
import { OrganizationHome } from './OrganizationHome'
import { OrganizationNavigation } from './OrganizationNavigation'
import { Organizations } from './Organizations'
import { OrganizationSwitcher } from './OrganizationSwitcher'

afterEach(() => {
  cleanup()
  sessionStorage.clear()
})

function renderWithRouter(children: React.ReactNode, path = '/') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[path]}>{children}</MemoryRouter></QueryClientProvider>)
}

it.each([
  ['Owner', true],
  ['Admin', true],
  ['Member', false],
  ['Manager', false],
])('shows organization settings according to the selected role %s', async (role, canManage) => {
  const api: ApiRequest = async <T,>() => ({ id: 'one', name: 'First', role } as T)
  renderWithRouter(<Routes><Route path="/organizations/:organizationId" element={<OrganizationHome api={api} subject="user" />} /></Routes>, '/organizations/one')

  expect(await screen.findByText('First')).toBeTruthy()
  expect(Boolean(screen.queryByRole('link', { name: 'Organization settings' }))).toBe(canManage)
})

it.each([['Owner', true], ['Admin', true], ['Member', false]])(
  'provides collapsible navigation for %s with permitted settings',
  async (role, canManage) => {
    const api: ApiRequest = async <T,>() => ({ id: 'one', name: 'First', role } as T)
    renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one')

    expect(await screen.findByRole('link', { name: 'Dashboard' })).toBeTruthy()
    expect(Boolean(screen.queryByRole('link', { name: 'Organization settings' }))).toBe(canManage)
    fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
    expect(screen.getByRole('link', { name: 'Dashboard' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Expand navigation' })).toBeTruthy()
  },
)

it('keeps expanded and collapsed organization navigation accessible', async () => {
  const api: ApiRequest = async <T,>() => ({ id: 'one', name: 'First', role: 'Owner' } as T)
  const { baseElement } = renderWithRouter(<OrganizationNavigation api={api} subject="user" organizationId="one" />, '/organizations/one')
  await screen.findByRole('link', { name: 'Dashboard' })
  const options = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, options)).violations).toEqual([])
  fireEvent.click(screen.getByRole('button', { name: 'Collapse navigation' }))
  expect((await axe.run(baseElement, options)).violations).toEqual([])
})

it('switches organization context and offers the complete paged selector', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path.startsWith('/me/organizations?'))
      return { items: [{ id: 'one', name: 'First', role: 'Owner' }, { id: 'two', name: 'Second', role: 'User' }], nextCursor: 'more' } as T
    return { id: 'one', name: 'First', role: 'Owner' } as T
  }
  function CurrentOrganization() {
    const { organizationId = '' } = useParams()
    return <><OrganizationSwitcher api={api} subject="user" organizationId={organizationId} /><span>Current: {organizationId}</span></>
  }
  renderWithRouter(<Routes><Route path="/organizations/:organizationId" element={<CurrentOrganization />} />
    <Route path="/" element={<span>All organizations</span>} /></Routes>, '/organizations/one')

  fireEvent.click(await screen.findByRole('button', { name: 'Current organization: First' }))
  expect(await screen.findByRole('menuitem', { name: 'All organizations' })).toBeTruthy()
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Second (User)' }))
  expect(await screen.findByText('Current: two')).toBeTruthy()
})

it.each([
  [null, true],
  ['next-page', false],
])('automatically enters a sole organization only when there is no next page', async (nextCursor, redirects) => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: 'one', name: 'First', role: 'User' }], nextCursor } as T
  }
  renderWithRouter(<Routes>
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified autoSelect />} />
    <Route path="/organizations/:organizationId" element={<span>Organization home</span>} />
  </Routes>)

  expect(await screen.findByText(redirects ? 'Organization home' : 'First')).toBeTruthy()
})

it('keeps the final page of a multi-page organization list visible', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    if (path.includes('cursor=next')) return { items: [{ id: 'last', name: 'Last', role: 'User' }], nextCursor: null } as T
    return { items: [{ id: 'first', name: 'First', role: 'User' }], nextCursor: 'next' } as T
  }
  renderWithRouter(<Routes>
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified autoSelect />} />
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
    <Route path="/" element={<Organizations api={api} subject="user" emailVerified autoSelect />} />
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
      key: 'organization-attempt.original', organizationName: 'First', onboarding: true,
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
    idempotencyKey: 'organization-attempt.original', body: { organizationName: 'First' },
  }))
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt', expect.objectContaining({ method: 'POST' }))
})

it('shows a completed attempt for review instead of creating another organization', async () => {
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
  expect(await screen.findByText(/Organization created: First/)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Open organization' }).getAttribute('href')).toBe('/organizations/existing')
  fireEvent.click(screen.getByRole('button', { name: 'Start another organization' }))
  expect(await screen.findByRole('textbox', { name: 'Organization name' })).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/organization-creation-attempt/organization-attempt.original?completed=true', { method: 'DELETE' })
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
