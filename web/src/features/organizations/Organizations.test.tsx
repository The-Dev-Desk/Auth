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

it('provides separate open and manage actions only for administrators', async () => {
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
  expect(screen.getByRole('link', { name: 'Manage First' }).getAttribute('href')).toBe('/organizations/first/manage')
  expect(screen.getByRole('link', { name: 'Manage Second' }).getAttribute('href')).toBe('/organizations/second/manage')
  expect(screen.queryByRole('link', { name: 'Manage Third' })).toBeNull()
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
  fireEvent.change(screen.getByRole('textbox', { name: 'Search organizations by name or ID' }), { target: { value: 'De' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Search organizations by name or ID' }), { target: { value: 'Desk' } })
  expect(screen.queryByText('Second')).toBeNull()
  expect(mockApi).not.toHaveBeenCalledWith('/me/organizations?pageSize=25&sort=name&search=De', expect.anything())
  await waitFor(() => expect(mockApi).toHaveBeenCalledWith('/me/organizations?pageSize=25&sort=name&search=Desk', expect.objectContaining({ signal: expect.any(AbortSignal) })))
  expect(mockApi).not.toHaveBeenCalledWith(expect.stringContaining('search=Desk&cursor='), expect.anything())
  expect(screen.queryByRole('button', { name: 'Previous organizations' })).toBeNull()
  fireEvent.change(screen.getByRole('textbox', { name: 'Search organizations by name or ID' }), { target: { value: '' } })
  expect(await screen.findByText('First')).toBeTruthy()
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
  expect(await screen.findByText(/You're not a member of any active organizations/)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create organization' })).toBeTruthy()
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

  expect(await screen.findByText(/You're not a member of any active organizations/)).toBeTruthy()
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
