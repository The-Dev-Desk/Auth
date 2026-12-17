// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { SsoSignIn } from './SsoSignIn'

const login = vi.fn()
vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => ({ loginWithRedirect: login }) }))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); login.mockReset() })

it('routes the organization ID through the active connection', async () => {
  const fetchMock = vi.fn(async () => new Response(JSON.stringify({ connection: 'identity-customer' }), { status: 200 }))
  vi.stubGlobal('fetch', fetchMock)
  login.mockResolvedValue(undefined)
  render(<MemoryRouter initialEntries={['/sso?organization=12345678-9abc-4def-8123-456789abcdef']}><SsoSignIn /></MemoryRouter>)
  fireEvent.click(screen.getByRole('button', { name: 'Continue with SSO' }))
  await waitFor(() => expect(login).toHaveBeenCalledWith({
    appState: { returnTo: '/' }, authorizationParams: { connection: 'identity-customer', prompt: 'login' },
  }))
  expect(fetchMock).toHaveBeenCalledWith('/v1/sso/12345678-9abc-4def-8123-456789abcdef', expect.objectContaining({
    cache: 'no-store', credentials: 'omit', redirect: 'error',
  }))
})

it('does not redirect when the connection is unavailable or malformed', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ connection: '../invalid' }), { status: 200 })))
  render(<MemoryRouter initialEntries={['/sso?organization=12345678-9abc-4def-8123-456789abcdef']}><SsoSignIn /></MemoryRouter>)
  fireEvent.click(screen.getByRole('button', { name: 'Continue with SSO' }))
  expect(await screen.findByRole('alert')).toBeTruthy()
  expect(login).not.toHaveBeenCalled()
})
