// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import axe from 'axe-core'
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { Organizations } from './Organizations'

vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({ user: { email: 'member@example.test' } }),
}))

afterEach(() => {
  cleanup()
  sessionStorage.clear()
  vi.unstubAllEnvs()
})

function withCreationAttempts(api: ApiRequest, onboarding: boolean): ApiRequest {
  let attempt: { key: string; organizationName: string; onboarding: boolean; expiresAt: string; organizationId: string | null } | null = null
  return async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/organization-creation-attempt') {
      if (options?.method === 'POST') {
        const body = options.body as { organizationName: string }
        attempt = { key: 'organization-attempt.test', organizationName: body.organizationName, onboarding, expiresAt: '2099-01-01T00:00:00Z', organizationId: null }
      }
      return { attempt, started: true } as T
    }
    return await api<T>(path, options)
  }
}

it('shows one retryable alert when both organization lists are rate limited', async () => {
  const limited = new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
  let blocked = true
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations')) {
      if (blocked) throw limited
      return { items: [], nextCursor: null } as T
    }
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Organizations api={api} subject="user" emailVerified /></MemoryRouter></QueryClientProvider>)
  await waitFor(() => expect(client.getQueryState(['archived-organizations', 'user', null])?.status).toBe('error'))
  await waitFor(() => expect(screen.getAllByRole('alert')).toHaveLength(1))
  blocked = false
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  expect(await screen.findByText(/Create your first organization/)).toBeTruthy()
  await waitFor(() => expect(client.getQueryState(['archived-organizations', 'user', null])?.status).toBe('success'))
})

it('opens organization workspaces for every role', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [
      { id: 'first', name: 'First', role: 'Owner' },
      { id: 'second', name: 'Second', role: 'Admin' },
      { id: 'third', name: 'Third', role: 'Member' },
    ], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Organizations api={api} subject="user" emailVerified /></MemoryRouter></QueryClientProvider>)

  expect((await screen.findByRole('link', { name: 'Open First (Owner)' })).getAttribute('href')).toBe('/organizations/first')
  expect(screen.getByRole('link', { name: 'Open Second (Admin)' }).getAttribute('href')).toBe('/organizations/second')
  expect(screen.getByRole('link', { name: 'Open Third (Member)' }).getAttribute('href')).toBe('/organizations/third')
  const create = screen.getByRole('button', { name: 'Create organization' })
  expect(create.classList.contains('MuiButton-outlined')).toBe(true)
  expect(create.parentElement).toBe(screen.getByRole('heading', { name: 'Organizations' }).parentElement)
  expect(within(screen.getByRole('link', { name: 'Open First (Owner)' })).getByText('Owner').closest('.MuiChip-outlined')).toBeTruthy()
})

it('sends and recovers the description from the saved creation attempt', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') return { organizationDescriptions: true } as T
    if (path === '/organization-creation-attempt') return options?.method === 'POST'
      ? { started: true, attempt: { key: 'attempt', organizationName: 'Example', description: 'Shared work', onboarding: false, organizationId: null } } as T
      : { attempt: null } as T
    if (path === '/organizations') return { organizationId: 'new-org' } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/create-organization']}>
    <Routes><Route path="/create-organization" element={<Organizations api={api} subject="user" emailVerified createRequested />} />
      <Route path="/organizations/:organizationId" element={<span>Opened</span>} /></Routes>
  </MemoryRouter></QueryClientProvider>)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Example' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Description (optional)' }), { target: { value: ' Shared work ' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText('Opened')).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/organization-creation-attempt', expect.objectContaining({
    body: { organizationName: 'Example', description: 'Shared work' },
  }))
  expect(calls).toHaveBeenCalledWith('/organizations', expect.objectContaining({
    body: { organizationName: 'Example', description: 'Shared work' }, idempotencyKey: 'attempt',
  }))
})

it('opens a new creation form after a successful creation and closes the previous attempt on submission', async () => {
  type Attempt = { key: string; organizationName: string; onboarding: boolean; expiresAt: string; organizationId: string | null }
  let attempt: Attempt | null = null
  let sequence = 0
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations'))
      return { items: [], nextCursor: null } as T
    if (path === '/organization-creation-attempt') {
      if (options?.method === 'POST') {
        const body = options.body as { organizationName: string }
        attempt = { key: `attempt-${++sequence}`, organizationName: body.organizationName, onboarding: false, expiresAt: '2099-01-01T00:00:00Z', organizationId: null }
      }
      return { attempt, started: true } as T
    }
    if (path === '/organization-creation-attempt/attempt-1?completed=true' && options?.method === 'DELETE') {
      attempt = null
      return undefined as T
    }
    if (path === '/organizations' && options?.method === 'POST' && attempt) {
      attempt.organizationId = `org-${sequence}`
      return { organizationId: attempt.organizationId } as T
    }
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/']}>
    <Routes>
      <Route path="/" element={<Organizations api={api} subject="user" emailVerified />} />
      <Route path="/organizations/:organizationId" element={<Link to="/">Back to organizations</Link>} />
    </Routes>
  </MemoryRouter></QueryClientProvider>)

  fireEvent.click(await screen.findByRole('button', { name: 'Create organization' }))
  let dialog = await screen.findByRole('dialog')
  fireEvent.change(await within(dialog).findByRole('textbox', { name: 'Organization name' }), { target: { value: 'First' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Create organization' }))
  fireEvent.click(await screen.findByRole('link', { name: 'Back to organizations' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Create organization' }))
  dialog = await screen.findByRole('dialog')
  const name = await within(dialog).findByRole('textbox', { name: 'Organization name' })
  expect(within(dialog).queryByText(/You recently created/)).toBeNull()
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt/attempt-1?completed=true', expect.anything())
  fireEvent.change(name, { target: { value: 'Second' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByRole('link', { name: 'Back to organizations' })).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/organization-creation-attempt/attempt-1?completed=true', { method: 'DELETE' })
  expect(calls).toHaveBeenCalledWith('/organizations', expect.objectContaining({
    body: { organizationName: 'Second' }, idempotencyKey: 'attempt-2',
  }))
})

it('requires confirmation before creating another organization with the completed name', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path === '/organization-creation-attempt' && options?.method !== 'POST') return { attempt: {
      key: 'previous', organizationName: 'First Company', onboarding: false, organizationId: 'existing',
    } } as T
    if (path === '/organization-creation-attempt/previous?completed=true') return undefined as T
    if (path === '/organization-creation-attempt' && options?.method === 'POST') return { started: true, attempt: {
      key: 'new', organizationName: 'first   company', onboarding: false, organizationId: null,
    } } as T
    if (path === '/organizations') return { organizationId: 'new-org' } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/create-organization']}>
    <Routes><Route path="/create-organization" element={<Organizations api={api} subject="user" emailVerified createRequested />} />
      <Route path="/organizations/:organizationId" element={<span>Opened</span>} /></Routes>
  </MemoryRouter></QueryClientProvider>)

  const name = await screen.findByRole('textbox', { name: 'Organization name' })
  fireEvent.change(name, { target: { value: 'first   company' } })
  const submit = screen.getByRole('button', { name: 'Create organization' }) as HTMLButtonElement
  expect(screen.getByText(/An organization named First Company was already created/)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Open organization' }).getAttribute('href')).toBe('/organizations/existing')
  expect(submit.disabled).toBe(true)
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt/previous?completed=true', expect.anything())
  fireEvent.click(screen.getByRole('checkbox', { name: 'Create a separate organization with this name' }))
  expect(submit.disabled).toBe(false)
  fireEvent.change(name, { target: { value: 'First Company' } })
  expect(submit.disabled).toBe(true)
  fireEvent.click(screen.getByRole('checkbox', { name: 'Create a separate organization with this name' }))
  fireEvent.click(submit)
  expect(await screen.findByText('Opened')).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/organization-creation-attempt/previous?completed=true', { method: 'DELETE' })
})

it.each([500, 409])('preserves recovery and surfaces a %s error when closing a completed attempt fails', async (status) => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path === '/organization-creation-attempt') return { attempt: {
      key: 'previous', organizationName: 'First', onboarding: false, organizationId: 'existing',
    } } as T
    if (path === '/organization-creation-attempt/previous?completed=true')
      throw new ApiError(status, 'test', 'Could not close previous setup')
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="user" emailVerified createRequested />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Second' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText('Could not close previous setup')).toBeTruthy()
  expect(screen.queryByRole('link', { name: 'Open organization' })).toBeNull()
  expect(client.getQueryData(['organization-creation-attempt', 'user'])).toEqual(expect.objectContaining({
    attempt: expect.objectContaining({ key: 'previous', organizationId: 'existing' }),
  }))
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt', expect.objectContaining({ method: 'POST' }))
  if (status === 409) expect(calls.mock.calls.filter(([path]) => path === '/organization-creation-attempt')).toHaveLength(2)
})

it('shows only the rate limit error when creating a different organization and allows retry', async () => {
  let blocked = true
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations'))
      return { items: [], nextCursor: null } as T
    if (path === '/organization-creation-attempt') return options?.method === 'POST'
      ? { started: true, attempt: { key: 'new', organizationName: 'Second', onboarding: false, organizationId: null } } as T
      : { attempt: { key: 'previous', organizationName: 'First', onboarding: false, organizationId: 'existing' } } as T
    if (path === '/organization-creation-attempt/previous?completed=true') {
      if (blocked) throw new ApiError(429, 'urn:identity:errors:rate-limited', 'Too many requests')
      return undefined as T
    }
    if (path === '/organizations') return { organizationId: 'new-org' } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/']}>
    <Routes>
      <Route path="/" element={<Organizations api={api} subject="user" emailVerified />} />
      <Route path="/organizations/:organizationId" element={<span>Opened</span>} />
    </Routes>
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Create organization' }))
  const dialog = await screen.findByRole('dialog')
  fireEvent.change(await within(dialog).findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Second' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Create organization' }))
  expect(await within(dialog).findByText(/Too many requests/)).toBeTruthy()
  expect(within(dialog).getAllByRole('alert')).toHaveLength(1)
  expect(within(dialog).queryByText(/previous organization is still available/i)).toBeNull()
  blocked = false
  fireEvent.click(within(dialog).getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText('Opened')).toBeTruthy()
})

it('does not start a described organization on an older API', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') return {} as T
    if (path === '/organization-creation-attempt') return { attempt: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Organizations api={api} subject="user" emailVerified createRequested /></MemoryRouter></QueryClientProvider>)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Example' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Description (optional)' }), { target: { value: 'Shared work' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/descriptions are not supported by this service yet/i)).toBeTruthy()
  expect(calls).not.toHaveBeenCalledWith('/organization-creation-attempt', expect.objectContaining({ method: 'POST' }))
})

it('discards an attempt that did not retain the requested description', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') return { organizationDescriptions: true } as T
    if (path === '/organization-creation-attempt') return options?.method === 'POST'
      ? { started: true, attempt: { key: 'attempt', organizationName: 'Example', onboarding: false, organizationId: null } } as T
      : { attempt: null } as T
    if (path === '/organization-creation-attempt/attempt?completed=false') return undefined as T
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Organizations api={api} subject="user" emailVerified createRequested /></MemoryRouter></QueryClientProvider>)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Example' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Description (optional)' }), { target: { value: 'Shared work' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/setup was discarded/i)).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/organization-creation-attempt/attempt?completed=false', { method: 'DELETE' })
  expect(calls).not.toHaveBeenCalledWith('/organizations', expect.anything())
})

it('shows descriptions in organization cards', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: 'one', name: 'First', description: 'Shared workspace', role: 'Member' }], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Organizations api={api} subject="user" emailVerified /></MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText('Shared workspace')).toBeTruthy()
})

it('keeps recovery controls hidden while creation is pending and restores them after an error', async () => {
  let rejectCreation: ((reason: Error) => void) | undefined
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations'))
      return { items: [], nextCursor: null } as T
    if (path === '/organization-creation-attempt') return options?.method === 'POST'
      ? { started: true, attempt: { key: 'attempt', organizationName: 'Example', onboarding: false, organizationId: null } } as T
      : { attempt: null } as T
    if (path === '/organizations' && options?.method === 'POST')
      return await new Promise<T>((_resolve, reject) => { rejectCreation = reject })
    throw new Error(`Unexpected request: ${path}`)
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="user" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Create organization' }))
  const dialog = await screen.findByRole('dialog')
  fireEvent.change(await within(dialog).findByRole('textbox', { name: 'Organization name' }), { target: { value: 'Example' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Create organization' }))
  await waitFor(() => expect(rejectCreation).toBeDefined())
  expect(within(dialog).getByRole('status').textContent).toContain('Creating your organization')
  expect(within(dialog).queryByRole('button', { name: 'Resume setup' })).toBeNull()
  await act(async () => rejectCreation?.(new Error('Creation could not be confirmed')))
  expect(await within(dialog).findByText('Creation could not be confirmed')).toBeTruthy()
  expect(within(dialog).getByRole('button', { name: 'Resume setup' })).toBeTruthy()
})

it('lists owned archived organizations and restores the selected version', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me') return { id: 'user' }
    if (path === '/capabilities') return { organizationDeletion: false }
    if (path.startsWith('/me/organizations')) return { items: [], nextCursor: null }
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null }
    return { version: 4 }
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi as ApiRequest} subject="test-subject" emailVerified /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText('Archived org')).toBeTruthy()
  expect(await screen.findByText('Automatic deletion is not configured.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Restore' }))
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/organizations/archived/restore', {
    method: 'POST', expectedVersion: 3,
  }))
})

it('pages archived organizations without fetching every page', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me') return { id: 'user' }
    if (path === '/capabilities') return { organizationDeletion: false }
    if (path.includes('/me/archived-organizations') && path.includes('cursor=next'))
      return { items: [], nextCursor: null }
    if (path.startsWith('/me/archived-organizations'))
      return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: 'next' }
    return { items: [], nextCursor: null }
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={mockApi as ApiRequest} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)

  await screen.findByText('Archived org')
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('cursor=next'))
  fireEvent.click(screen.getByRole('button', { name: 'Next archived organizations' }))
  expect(await screen.findByText('No archived organizations on this page.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Previous archived organizations' }))
  expect(await screen.findByText('Archived org')).toBeTruthy()
})

it('explains the recovery period when automatic deletion is enabled', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') return { organizationDeletion: true } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null } as T
    return { items: [], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/older archives without an archive date are retained/i)).toBeTruthy()
})

it('does not claim automatic deletion is disabled when its status cannot be checked', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path === '/capabilities') throw new Error('unavailable')
    if (path.startsWith('/me/archived-organizations')) return { items: [{ id: 'archived', name: 'Archived org', version: 3 }], nextCursor: null } as T
    return { items: [], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  expect(await screen.findByText(/could not check whether automatic deletion is enabled/i)).toBeTruthy()
  expect(screen.queryByText('Automatic deletion is not configured.')).toBeNull()
})

it('searches and pages organizations on the server', async () => {
  const mockApi = vi.fn(async (path: string) => {
    if (path === '/me') return { id: 'user' }
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null }
    if (path.includes('search=NoMatch')) return { items: [], nextCursor: null }
    if (path.includes('cursor=next')) return { items: [{ id: 'second', name: 'Second', role: 'Member' }], nextCursor: null }
    return { items: [{ id: 'first', name: 'First', role: 'Owner' }], nextCursor: 'next' }
  })

  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={mockApi as ApiRequest} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)

  expect(await screen.findByText('First')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Next organizations' }))
  expect(await screen.findByText('Second')).toBeTruthy()
  expect(screen.getByText('Member')).toBeTruthy()
  const searchInput = screen.getByRole('textbox', { name: 'Search organizations by name or ID' })
  const searchField = searchInput.closest<HTMLElement>('.MuiFormControl-root')!
  fireEvent.change(searchInput, { target: { value: 'De' } })
  fireEvent.change(searchInput, { target: { value: 'Desk' } })
  expect(within(searchField).getByRole('status').textContent).toBe('Loading organizations')
  expect(screen.queryByText('Second')).toBeNull()
  expect(mockApi).not.toHaveBeenCalledWith('/me/organizations?pageSize=25&sort=name&search=De', expect.anything())
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/me/organizations?pageSize=25&sort=name&search=Desk', expect.objectContaining({ signal: expect.any(AbortSignal) })))
  await waitFor(() => expect(within(searchField).getByRole('status').textContent).toBe(''))
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('search=Desk&cursor='), expect.anything())
  expect(screen.queryByRole('button', { name: 'Previous organizations' })).toBeNull()
  fireEvent.change(screen.getByRole('textbox', { name: 'Search organizations by name or ID' }), { target: { value: '' } })
  expect(await screen.findByText('First')).toBeTruthy()
  fireEvent.change(searchInput, { target: { value: 'NoMatch' } })
  expect(await screen.findByText('No organizations match your search.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create organization' }).classList.contains('MuiButton-outlined')).toBe(true)
})

it('shows full IDs when shortened IDs collide on the current page', async () => {
  const first = '12345678-1111-1111-1111-123456789abc'
  const second = '12345678-2222-2222-2222-123456789abc'
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user' } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: first, name: 'First', role: 'Owner' }, { id: second, name: 'Second', role: 'Owner' }], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)

  expect(await screen.findByText(`ID: ${first}`)).toBeTruthy()
  expect(screen.getByText(`ID: ${second}`)).toBeTruthy()
})

it('has no detectable accessibility violations in the organization list and create dialog', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') return { id: 'user', ownsOrganization: true } as T
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null } as T
    return { items: [{ id: '12345678-1234-1234-1234-123456789abc', name: 'Example', role: 'Owner' }], nextCursor: null } as T
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { baseElement } = render(<QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified />
  </MemoryRouter></QueryClientProvider>)
  await screen.findByText('Example')
  let result = await axe.run(baseElement, { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } })
  expect(result.violations).toEqual([])
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByRole('dialog')).toBeTruthy()
  result = await axe.run(baseElement, { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } })
  expect(result.violations).toEqual([])
})

it('onboards an unregistered identity with an idempotency key', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockImplementation(async (path: string) => path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations')
      ? { items: [], nextCursor: null }
      : { organizationId: 'new-org', id: 'user' })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) =>
    await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={withCreationAttempts(api, true)} subject="test-subject" emailVerified createRequested /></MemoryRouter>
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

it('registers a verified user without creating an organization', async () => {
  const api: ApiRequest = async <T,>(path: string) => {
    if (path === '/me') throw new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found')
    if (path === '/me/registration') return { id: 'user', ownsOrganization: false } as T
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations'))
      return { items: [], nextCursor: null } as T
    throw new Error(`Unexpected request: ${path}`)
  }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter><Organizations api={api} subject="new-user" emailVerified /></MemoryRouter>
  </QueryClientProvider>)
  expect(await screen.findByText(/Create your first organization/)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create organization' }).classList.contains('MuiButton-contained')).toBe(true)
  expect(screen.queryByRole('textbox', { name: 'Search organizations by name or ID' })).toBeNull()
})

it('offers recovery when standalone registration finds an unfinished onboarding attempt', async () => {
  const api: ApiRequest = async (path: string) => {
    if (path === '/me') throw new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found')
    if (path === '/me/registration') throw new ApiError(409, 'urn:identity:errors:organization-attempt-pending', 'Setup in progress')
    throw new Error(`Unexpected request: ${path}`)
  }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter><Organizations api={api} subject="pending-user" emailVerified /></MemoryRouter>
  </QueryClientProvider>)
  expect(await screen.findByRole('link', { name: 'Continue setup' })).toBeTruthy()
})

it('does not fetch organization lists while completing onboarding and reloads them on return', async () => {
  let finishProfile: ((value: { id: string }) => void) | undefined
  let created = false
  const mockApi = vi.fn(async (path: string, _options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me') {
      if (!created) throw new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found')
      return await new Promise<{ id: string }>((resolve) => { finishProfile = resolve })
    }
    if (path === '/onboarding/organizations') {
      created = true
      return { organizationId: 'new-org' }
    }
    if (path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null }
    if (path.startsWith('/me/organizations')) return { items: [{ id: 'new-org', name: 'Example', role: 'Owner' }], nextCursor: null }
    throw new Error(`Unexpected request: ${path}`)
  })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={['/create-organization']}><Routes>
    <Route path="/create-organization" element={<Organizations api={withCreationAttempts(api, true)} subject="test-subject" emailVerified createRequested />} />
    <Route path="/" element={<Organizations api={withCreationAttempts(api, true)} subject="test-subject" emailVerified />} />
    <Route path="/organizations/:id" element={<Link to="/">All organizations</Link>} />
  </Routes></MemoryRouter></QueryClientProvider>)

  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  await waitFor(() => expect(finishProfile).toBeDefined())
  act(() => { client.setQueryData(['profile', 'test-subject'], { id: 'user' }) })
  expect(await screen.findByText('Opening your organization…')).toBeTruthy()
  expect(mockApi.mock.calls.map(([path]) => path)).not.toEqual(expect.arrayContaining([
    expect.stringMatching(/^\/me\/(archived-)?organizations/),
  ]))

  await act(async () => { finishProfile?.({ id: 'user' }) })
  fireEvent.click(await screen.findByRole('link', { name: 'All organizations' }))
  expect(await screen.findByText('Example')).toBeTruthy()
  expect(mockApi).toHaveBeenCalledWith(expect.stringContaining('/me/organizations?'), expect.anything())
})

it('refreshes the organization list after an existing user creates an organization', async () => {
  const mockApi = vi.fn(async (path: string, _options?: Parameters<ApiRequest>[1]) => {
    if (path === '/me') return { id: 'user', ownsOrganization: true }
    if (path === '/organizations') return { organizationId: 'new-org' }
    if (path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations')) return { items: [], nextCursor: null }
    throw new Error(`Unexpected request: ${path}`)
  })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter><Routes>
    <Route path="/" element={<Organizations api={withCreationAttempts(api, false)} subject="test-subject" emailVerified />} />
    <Route path="/organizations/:id" element={<p>Organization created</p>} />
  </Routes></MemoryRouter></QueryClientProvider>)

  expect(await screen.findByText(/Create your first organization/)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText('Organization created')).toBeTruthy()
  expect(mockApi.mock.calls.filter(([path]) => path.startsWith('/me/organizations?')).length).toBeGreaterThanOrEqual(2)
})

it('explains how to recover when onboarding finds a registered email', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockRejectedValueOnce(new ApiError(409, 'urn:identity:errors:email-already-registered', 'Email already registered'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={withCreationAttempts(mockApi, true)} subject="test-subject" emailVerified createRequested /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/sign in using your original account or contact support/i)).toBeTruthy()
})

it('shows check-email guidance instead of onboarding for an explicitly unverified identity', async () => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'false')
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={mockApi} subject="test-subject" emailVerified={false} createRequested /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.queryByRole('textbox', { name: /Organization name/ })).toBeNull()
  expect(screen.getByText(/contact support for help verifying your email/i)).toBeTruthy()
  expect(mockApi).toHaveBeenCalledTimes(1)
  expect(mockApi).toHaveBeenCalledWith('/me')
})

it('allows onboarding when the email verification claim is missing', async () => {
  const mockApi = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={withCreationAttempts(mockApi, true)} subject="test-subject" emailVerified={undefined} createRequested /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('textbox', { name: /Organization name/ })).toBeTruthy()
  expect(screen.getByText(/before creating your organization, verify/i)).toBeTruthy()
})

it('allows retrying onboarding after the provider verifies the email, without changing the request key', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockRejectedValueOnce(new ApiError(403, 'urn:identity:errors:identity-not-verified', 'Identity not verified'))
    .mockImplementation(async (path: string) => path.startsWith('/me/organizations') || path.startsWith('/me/archived-organizations')
      ? { items: [], nextCursor: null }
      : { organizationId: 'new-org', id: 'user' })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={withCreationAttempts(mockApi, true)} subject="test-subject" emailVerified createRequested /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
  fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
  expect(await screen.findByText(/your email isn’t verified yet/i)).toBeTruthy()
  const firstRequest = mockApi.mock.calls[1][1]
  fireEvent.click(screen.getByRole('button', { name: 'Resume setup' }))
  await waitFor(() => expect(mockApi.mock.calls[2][1]).toEqual(firstRequest))
})

it('does not treat a verification redirect as proof that the email is verified', async () => {
  const mockApi = vi.fn()
    .mockRejectedValueOnce(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
    .mockRejectedValueOnce(new ApiError(403, 'urn:identity:errors:identity-not-verified', 'Identity not verified'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter><Organizations api={withCreationAttempts(mockApi, true)} subject="test-subject" emailVerified={false} verificationContinued /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Check again' })).toBeTruthy()
  expect(mockApi).toHaveBeenCalledWith('/me/registration', { method: 'POST' })
})

it('keeps verification and first-organization setup accessible', async () => {
  const api = vi.fn().mockRejectedValue(new ApiError(404, 'urn:identity:errors:user-inaccessible', 'User not found'))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const page = (verificationContinued: boolean) => <QueryClientProvider client={client}><MemoryRouter>
    <Organizations api={api} subject="test-subject" emailVerified={false} createRequested verificationContinued={verificationContinued} />
  </MemoryRouter></QueryClientProvider>
  const { baseElement, rerender } = render(page(false))
  await screen.findByRole('heading', { name: 'Verify your email' })
  const options = { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } }
  expect((await axe.run(baseElement, options)).violations).toEqual([])
  rerender(page(true))
  expect(screen.getByRole('heading', { name: 'Set up your organization' })).toBeTruthy()
  expect((await axe.run(baseElement, options)).violations).toEqual([])
})
