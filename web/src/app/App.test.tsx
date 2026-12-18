// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { App } from './App'

const auth = vi.hoisted(() => ({
  loginWithRedirect: vi.fn(),
  getAccessTokenSilently: vi.fn(),
  logout: vi.fn(),
  isLoading: false,
  isAuthenticated: false,
  user: undefined as { sub: string; email: string; email_verified?: boolean } | undefined,
}))
vi.mock('../brand', () => ({ brand: { name: 'Example Company', markUrl: '/brand/example.svg' } }))
vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => auth,
}))

beforeEach(() => {
  vi.stubEnv('VITE_MANAGED_VERIFICATION_ENABLED', 'false')
  auth.isAuthenticated = false
  auth.isLoading = false
  auth.user = undefined
  auth.loginWithRedirect.mockReset().mockResolvedValue(undefined)
  auth.getAccessTokenSilently.mockReset()
  auth.logout.mockReset().mockResolvedValue(undefined)
  sessionStorage.clear()
  localStorage.clear()
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) =>
    String(input) === '/v1/invitations/prepare'
      ? new Response(JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown', organizationName: 'Example' }), { status: 200 })
      : new Response(null, { status: 404 }))
})
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllEnvs() })

it('allows an existing provider session to continue with the verified email and invitation after a handoff', async () => {
  sessionStorage.setItem('identity.verification-result', JSON.stringify({
    subject: 'verified-subject', email: 'verified@example.test', invitation: 'invitation-secret',
  }))
  sessionStorage.setItem('identity.invitation', 'invitation-secret')
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={['/invitations/accept?verification=complete']}>
    <App />
  </MemoryRouter></QueryClientProvider>)
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledExactlyOnceWith({
    appState: { returnTo: '/invitations/accept?verification=complete' },
    authorizationParams: { login_hint: 'verified@example.test' },
  }))
  expect(auth.logout).not.toHaveBeenCalled()
})

it('switches a different signed-in account and notifies other app windows', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'other-subject', email: 'other@example.test' }
  sessionStorage.setItem('identity.verification-result', JSON.stringify({
    subject: 'verified-subject', email: 'verified@example.test', invitation: null,
  }))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={['/?verification=complete']}>
    <App />
  </MemoryRouter></QueryClientProvider>)
  await waitFor(() => expect(auth.logout).toHaveBeenCalledExactlyOnceWith({
    logoutParams: { returnTo: window.location.origin },
  }))
  expect(localStorage.getItem('identity.session-switch')).toBeTruthy()
  expect(sessionStorage.getItem('identity.verification-result')).toBeTruthy()
})

it('continues without signing out when the verified account is already signed in', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'verified-subject', email: 'verified@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  sessionStorage.setItem('identity.verification-result', JSON.stringify({
    subject: 'verified-subject', email: 'verified@example.test', invitation: null,
  }))
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
  </QueryClientProvider>)
  await waitFor(() => expect(sessionStorage.getItem('identity.verification-result')).toBeNull())
  expect(auth.logout).not.toHaveBeenCalled()
  expect(auth.loginWithRedirect).not.toHaveBeenCalled()
})

it('offers signup recovery on the verification waiting page without a continue or sign-out button', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  ))
  try {
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
      </QueryClientProvider>,
    )

    expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account menu' })).toBeNull())
    expect(screen.queryByRole('link', { name: 'Continue' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Resend verification email' })).toBeNull()
    expect(screen.getByText(/contact support for help verifying your email/i)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Sign up with a different email' }))
    await waitFor(() => expect(auth.logout).toHaveBeenCalledWith({
      logoutParams: { returnTo: `${window.location.origin}?signup=restart` },
    }))
    expect(auth.loginWithRedirect).not.toHaveBeenCalled()
  } finally {
    fetchMock.mockRestore()
  }
})

it('shows a branded transition before determining whether email verification is needed', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  let finish: ((response: Response) => void) | undefined
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(() => new Promise((resolve) => { finish = resolve }))
  try {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
    </QueryClientProvider>)
    expect(await screen.findByText('Getting things ready…')).toBeTruthy()
    expect(screen.getByRole('status').textContent).toContain('Getting things ready…')
    expect(screen.getByRole('main').querySelector('img')?.getAttribute('src')).toBe('/brand/example.svg')
    expect(screen.queryByRole('banner')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account menu' })).toBeNull()
    await waitFor(() => expect(finish).toBeDefined())
    await act(async () => finish?.(new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }), {
      status: 404, headers: { 'Content-Type': 'application/problem+json' },
    })))
    expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Account menu' })).toBeNull()
  } finally {
    fetchMock.mockRestore()
  }
})

it('opens signup after returning from sign-out', async () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?signup=restart']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledExactlyOnceWith({
    appState: { returnTo: '/' },
    authorizationParams: { screen_hint: 'signup' },
  }))
})

it('reports when restarting signup after sign-out fails', async () => {
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?signup=restart']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByText(/unable to start signup/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create account' })).toBeTruthy()
})

it('explains which account to use and retains the invitation route for sign-in and signup', async () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown', organizationName: 'Example' }), { status: 200 },
  ))
  auth.loginWithRedirect.mockRejectedValueOnce(new Error('redirect failed'))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('link', { name: 'Example Company home' }).getAttribute('href')).toBe('/')
  expect(await screen.findByRole('heading', { name: 'You’ve been invited' })).toBeTruthy()
  expect(screen.getByText(/use the email address that received this invitation/i)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Example Company home' }).querySelector('img')?.getAttribute('src')).toBe('/brand/example.svg')
  expect(screen.queryByText('Your account')).toBeNull()
  expect(screen.queryByText('Identity')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'member@example.test' },
  })
  await screen.findByRole('button', { name: 'Create account' })
  fireEvent.click(screen.getByRole('button', { name: 'Create account' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'member@example.test', screen_hint: 'signup' },
  })
  vi.restoreAllMocks()
})

it('uses a neutral branded screen while the authentication session initializes', () => {
    auth.isLoading = true
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><App /></MemoryRouter></QueryClientProvider>)
    expect(screen.getByRole('status').textContent).toContain('Getting things ready…')
    expect(screen.queryByRole('banner')).toBeNull()
    expect(screen.queryByText(/signing you in/i)).toBeNull()
  })

  it.each([
    ['Sign in', 'Opening sign-in…'],
    ['Create account', 'Starting signup…'],
  ])('shows the correct transition when starting %s and recovers from failure', async (button, label) => {
    let fail: ((reason: Error) => void) | undefined
    auth.loginWithRedirect.mockImplementation(() => new Promise((_resolve, reject) => { fail = reject }))
    render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={[button === 'Create account' ? '/create-organization' : '/']}><App /></MemoryRouter></QueryClientProvider>)
    fireEvent.click(screen.getByRole('button', { name: button }))
    expect(screen.getByRole('status').textContent).toContain(label)
    expect(screen.queryByRole('banner')).toBeNull()
    await act(async () => fail?.(new Error('redirect failed')))
    expect(await screen.findByText('Unable to continue. Please try again.')).toBeTruthy()
    expect(screen.getByRole('button', { name: button })).toBeTruthy()
  })

  it('shows an invitation transition and restores the invitation if acceptance fails', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    sessionStorage.setItem('identity.invitation', 'secret')
    let finish: ((response: Response) => void) | undefined
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation((input) =>
      String(input) === '/v1/invitations/prepare'
        ? Promise.resolve(new Response(JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown', organizationName: 'Example' }), { status: 200 }))
        : new Promise((resolve) => { finish = resolve }))
    try {
      render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
      </QueryClientProvider>)
      fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
      expect(await screen.findByText('Accepting your invitation…')).toBeTruthy()
      expect(screen.queryByRole('banner')).toBeNull()
      await waitFor(() => expect(finish).toBeDefined())
      await act(async () => finish?.(new Response('{}', { status: 404, headers: { 'Content-Type': 'application/problem+json' } })))
      expect(await screen.findByText(/this invitation could not be accepted/i)).toBeTruthy()
      expect(screen.getByRole('button', { name: 'Try again' })).toBeTruthy()
      expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
    } finally {
      fetchMock.mockRestore()
    }
  })

it('shows a transition when switching invitation accounts and restores errors', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  sessionStorage.setItem('identity.invitation', 'secret')
  let fail: ((reason: Error) => void) | undefined
  auth.logout.mockImplementation(() => new Promise((_resolve, reject) => { fail = reject }))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={['/invitations/accept']}>
    <App />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with another account' }))
  expect(await screen.findByText('Switching accounts…')).toBeTruthy()
  await waitFor(() => expect(screen.queryByRole('banner')).toBeNull())
  await act(async () => fail?.(new Error('redirect failed')))
  expect(await screen.findByText('Unable to switch accounts. Please try again.')).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Sign in with another account' })).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('keeps the normal welcome screen outside the invitation route', () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('heading', { name: 'Welcome to Example Company' })).toBeTruthy()
  expect(screen.getByText(/sign in to access your organizations/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Create account' })).toBeTruthy()
})

it('preserves an organization deep link through sign-in', async () => {
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter initialEntries={['/organizations/example/manage']}>
    <App />
  </MemoryRouter></QueryClientProvider>)
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/organizations/example/manage' },
  }))
})

it('ends this tab session after an account switch and requires interactive sign-in', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><App /></MemoryRouter></QueryClientProvider>)
  act(() => {
    localStorage.setItem('identity.session-switch', 'another-tab')
    window.dispatchEvent(new StorageEvent('storage', { key: 'identity.session-switch' }))
  })

  expect(screen.getByRole('heading', { name: "You've been signed out" })).toBeTruthy()
  expect(screen.getByText('A sign-in with another account was started. Sign in to continue.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/' }, authorizationParams: { prompt: 'login' },
  }))
})

it('resumes the invitation after the account-switch logout returns to the app origin', async () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  sessionStorage.setItem('identity.invitation-switch', '1')
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ email: 'member@example.test', accountStatus: 'unknown', organizationName: 'Example' }), { status: 200 },
  ))
  render(<QueryClientProvider client={new QueryClient()}><MemoryRouter><App /></MemoryRouter></QueryClientProvider>)
  expect(await screen.findByRole('heading', { name: 'You’ve been invited' })).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  expect(sessionStorage.getItem('identity.invitation-switch')).toBeNull()
})

it('offers sign-in after verification when there is no session', async () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('heading', { name: 'Continue to sign in' })).toBeTruthy()
  expect(screen.getByText(/open the invitation email again/i)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/?verification=complete' } }))
})

it('returns to an existing invitation instead of organization setup after verification', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Accept invitation' })).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Set up your organization' })).toBeNull()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('opens the invited organization after acceptance', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  sessionStorage.setItem('identity.invitation', 'secret')
  const json = (body: object) => new Response(JSON.stringify(body), {
    status: 200, headers: { 'Content-Type': 'application/json' },
  })
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const path = String(input)
    if (path === '/v1/invitations/prepare') return json({ email: 'member@example.test', accountStatus: 'unknown', organizationName: 'Invited organization' })
    if (path === '/v1/invitations/accept') return json({ organizationId: 'invited-org' })
    if (path === '/v1/me/organizations/invited-org') return json({ id: 'invited-org', name: 'Invited organization', role: 'User' })
    throw new Error(`Unexpected request: ${path}`)
  })
  try {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/invitations/accept?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>)
    fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
    expect(await screen.findByText('Invited organization')).toBeTruthy()
    expect(sessionStorage.getItem('identity.invitation')).toBeNull()
    expect(screen.queryByRole('heading', { name: 'Set up your organization' })).toBeNull()
  } finally {
    fetchMock.mockRestore()
  }
})

it('uses provider verification to register after a verification link with a stale email claim', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const path = String(input)
    if (path === '/v1/me') return new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
      { status: 404, headers: { 'Content-Type': 'application/problem+json' } })
    if (path === '/v1/me/registration') return Response.json({ id: 'user', ownsOrganization: false })
    if (path.startsWith('/v1/me/organizations?') || path.startsWith('/v1/me/archived-organizations?'))
      return Response.json({ items: [], nextCursor: null })
    if (path === '/v1/capabilities') return Response.json({ accountDeletion: false, displayName: false })
    throw new Error(`Unexpected request: ${path}`)
  })
  try {
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
      </QueryClientProvider>,
    )
    expect(await screen.findByRole('heading', { name: 'Organizations' })).toBeTruthy()
    expect(screen.getByText(/return to your invitation tab or reopen the invitation email/i)).toBeTruthy()
    expect(await screen.findByText(/You're not a member of any active organizations/)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Account menu' }))
    expect(screen.getByRole('menuitem', { name: 'Sign out' })).toBeTruthy()
    fireEvent.click(screen.getByRole('menuitem', { name: 'Account settings' }))
    expect(await screen.findByRole('heading', { name: 'Account settings' })).toBeTruthy()
    expect(auth.loginWithRedirect).not.toHaveBeenCalled()
  } finally {
    fetchMock.mockRestore()
  }
})

  it('registers a verified user before opening an account settings deep link', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    let registered = false
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/v1/me') return registered
        ? Response.json({ id: 'user', ownsOrganization: false })
        : new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
          { status: 404, headers: { 'Content-Type': 'application/problem+json' } })
      if (path === '/v1/me/registration' && init?.method === 'POST') {
        registered = true
        return Response.json({ id: 'user', ownsOrganization: false })
      }
      if (path === '/v1/capabilities') return Response.json({ accountDeletion: false, displayName: false })
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/account']}><App /></MemoryRouter>
    </QueryClientProvider>)
    expect(await screen.findByRole('heading', { name: 'Account settings' })).toBeTruthy()
    expect(fetchMock).toHaveBeenCalledWith('/v1/me/registration', expect.objectContaining({ method: 'POST' }))
    expect(screen.queryByText(/user not found/i)).toBeNull()
  })

  it('keeps an unverified account on the verification screen until the provider confirms it', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    let verified = false
    let registered = false
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/v1/me') return registered
        ? Response.json({ id: 'user', ownsOrganization: false })
        : new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
          { status: 404, headers: { 'Content-Type': 'application/problem+json' } })
      if (path === '/v1/me/registration') {
        if (!verified) return new Response(JSON.stringify({ type: 'urn:identity:errors:identity-not-verified' }),
          { status: 403, headers: { 'Content-Type': 'application/problem+json' } })
        registered = true
        return Response.json({ id: 'user', ownsOrganization: false })
      }
      if (path === '/v1/capabilities') return Response.json({ accountDeletion: false, displayName: false })
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/account']}><App /></MemoryRouter>
    </QueryClientProvider>)
    expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
    expect(fetchMock).not.toHaveBeenCalledWith('/v1/me/display-name', expect.anything())
    verified = true
    fireEvent.click(screen.getByRole('button', { name: 'Check again' }))
    expect(await screen.findByRole('heading', { name: 'Account settings' })).toBeTruthy()
  })

  it('directs a new account with pending organization setup to resume it', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/v1/me') return new Response(JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
        { status: 404, headers: { 'Content-Type': 'application/problem+json' } })
      if (path === '/v1/me/registration') return new Response(JSON.stringify({ type: 'urn:identity:errors:organization-attempt-pending' }),
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } })
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/account']}><App /></MemoryRouter>
    </QueryClientProvider>)
    expect(await screen.findByText(/unfinished organization setup/)).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Continue setup' }).getAttribute('href')).toBe('/create-organization')
  })

  it('updates the account avatar immediately after saving a display name', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const path = String(input)
      if (path === '/v1/me') return Response.json({ id: 'user', ownsOrganization: false })
      if (path === '/v1/capabilities') return Response.json({ accountDeletion: false, displayName: true })
      if (path === '/v1/me/display-name') return Response.json({ displayName: init?.method === 'PUT' ? 'New name' : 'Old name' })
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/account']}><App /></MemoryRouter>
    </QueryClientProvider>)
    const field = await screen.findByRole('textbox', { name: 'Display name' })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Account menu' }).textContent).toBe('O'))
    fireEvent.change(field, { target: { value: 'New name' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save display name' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Account menu' }).textContent).toBe('N'))
  })

  it('loads the display name for the avatar on an organization deep link', async () => {
    auth.isAuthenticated = true
    auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
    auth.getAccessTokenSilently.mockResolvedValue('access-token')
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const path = String(input)
      if (path === '/v1/capabilities') return Response.json({ displayName: true })
      if (path === '/v1/me/display-name') return Response.json({ displayName: 'Personal name' })
      if (path === '/v1/me/organizations/org') return Response.json({ id: 'org', name: 'Example', role: 'Member' })
      if (path.startsWith('/v1/me/organizations?')) return Response.json({ items: [], nextCursor: null })
      throw new Error(`Unexpected request: ${path}`)
    })
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/organizations/org']}><App /></MemoryRouter>
    </QueryClientProvider>)
    await waitFor(() => expect(screen.getByRole('button', { name: 'Account menu' }).textContent).toBe('P'))
  })
it('shows organization creation progress and offers recovery if creation fails', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  let finish: ((response: Response) => void) | undefined
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    if (String(input) === '/v1/me') return Promise.resolve(new Response(
      JSON.stringify({ type: 'urn:identity:errors:user-inaccessible' }),
      { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
    ))
    if (String(input) === '/v1/organization-creation-attempt') return Promise.resolve(new Response(JSON.stringify({
      attempt: init?.method === 'POST' ? {
        key: 'organization-attempt.test', organizationName: 'Example', onboarding: true,
        expiresAt: '2099-01-01T00:00:00Z', organizationId: null,
      } : null,
      started: init?.method === 'POST',
    }), { status: 200, headers: { 'Content-Type': 'application/json' } }))
    if (String(input) === '/v1/onboarding/organizations') return new Promise((resolve) => { finish = resolve })
    throw new Error(`Unexpected request: ${String(input)}`)
  })
  try {
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={['/create-organization']}><App /></MemoryRouter>
    </QueryClientProvider>)
    fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
    fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
    expect(await screen.findByText('Creating your organization…')).toBeTruthy()
    await waitFor(() => expect(screen.queryByRole('banner')).toBeNull())
    await waitFor(() => expect(finish).toBeDefined())
    await act(async () => finish?.(new Response('{}', { status: 500, headers: { 'Content-Type': 'application/problem+json' } })))
    expect(await screen.findByText('Request failed (500)')).toBeTruthy()
    expect(screen.getByText(/Continue your existing setup: Example/)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Resume setup' })).toBeTruthy()
  } finally {
    fetchMock.mockRestore()
  }
})

it('opens the first organization without fetching the list during verification onboarding', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
  let created = false
  let finishProfile: (() => void) | undefined
  const json = (body: object, status = 200) => new Response(JSON.stringify(body), {
    status, headers: { 'Content-Type': status === 404 ? 'application/problem+json' : 'application/json' },
  })
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const path = String(input)
    if (path === '/v1/me') {
      if (!created) return json({ type: 'urn:identity:errors:user-inaccessible' }, 404)
      await new Promise<void>((resolve) => { finishProfile = resolve })
      return json({ id: 'user' })
    }
    if (path === '/v1/organization-creation-attempt') return json({
      attempt: init?.method === 'POST' ? {
        key: 'organization-attempt.test', organizationName: 'Example', onboarding: true,
        expiresAt: '2099-01-01T00:00:00Z', organizationId: null,
      } : null,
      started: init?.method === 'POST',
    })
    if (path === '/v1/onboarding/organizations') {
      created = true
      return json({ organizationId: 'new-org' })
    }
    if (path === '/v1/me/organizations/new-org') return json({ id: 'new-org', name: 'Example', role: 'Owner' })
    if (path.startsWith('/v1/me/organizations?') || path.startsWith('/v1/me/archived-organizations?') || path.startsWith('/v1/users?'))
      return json({ items: [], nextCursor: null })
    if (path === '/v1/roles') return json([])
    if (path === '/v1/capabilities') return json({ accountDeletion: false })
    throw new Error(`Unexpected request: ${path}`)
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } } })
  try {
    render(<StrictMode><QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/create-organization']}><App /></MemoryRouter>
    </QueryClientProvider></StrictMode>)
    fireEvent.change(await screen.findByRole('textbox', { name: /Organization name/ }), { target: { value: 'Example' } })
    fireEvent.click(screen.getByRole('button', { name: 'Create organization' }))
    await waitFor(() => expect(finishProfile).toBeDefined())
    act(() => { client.setQueryData(['profile', 'test-subject'], { id: 'user' }) })
    expect(await screen.findByText('Opening your organization…')).toBeTruthy()
    expect(fetchMock.mock.calls.map(([path]) => String(path))).not.toEqual(expect.arrayContaining([
      expect.stringMatching(/^\/v1\/me\/(archived-)?organizations\?/),
    ]))
    await act(async () => { finishProfile?.() })
    expect(await screen.findByRole('heading', { name: 'Welcome to Example Company' })).toBeTruthy()
    expect(screen.getByText('Example')).toBeTruthy()
  } finally {
    fetchMock.mockRestore()
  }
})

it('reports when sign-in after verification cannot start', async () => {
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/?verification=complete']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(await screen.findByText(/unable to start sign-in/i)).toBeTruthy()
})

it.each([false, undefined])('shows an invitation verification waiting page for an unverified claim (%s)', async (emailVerified) => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: emailVerified }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Resend verification email' })).toBeNull()
  expect(screen.getByText(/contact support for help verifying your email/i)).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Accept invitation' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Account menu' })).toBeNull()
  expect(auth.getAccessTokenSilently).not.toHaveBeenCalled()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('offers interactive recovery from a token timeout while retaining the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Timeout'), { error: 'timeout' }))
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(await screen.findByRole('button', { name: 'I’ve verified my email' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { login_hint: 'member@example.test' },
  }))
  expect(auth.getAccessTokenSilently).toHaveBeenCalledWith({ timeoutInSeconds: 10 })
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('offers sign-in recovery when no access token is available', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockResolvedValue('')
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
  expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('reports when interactive recovery cannot start, without losing the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: true }
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Login required'), { error: 'login_required' }))
  auth.loginWithRedirect.mockRejectedValue(new Error('redirect failed'))
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(await screen.findByRole('button', { name: 'Accept invitation' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  expect(await screen.findByText(/unable to start sign-in/i)).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})

it('allows changing accounts without losing the invitation', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  sessionStorage.setItem('identity.invitation', 'secret')
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  fireEvent.click(await screen.findByRole('button', { name: 'Sign in with another account' }))
  await waitFor(() => expect(auth.logout).toHaveBeenCalledWith({ logoutParams: { returnTo: window.location.origin } }))
  expect(localStorage.getItem('identity.session-switch')).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})
