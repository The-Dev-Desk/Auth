// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { App } from './App'

const auth = vi.hoisted(() => ({
  loginWithRedirect: vi.fn(),
  getAccessTokenSilently: vi.fn(),
  isAuthenticated: false,
  user: undefined as { sub: string; email: string; email_verified: boolean } | undefined,
}))
vi.mock('../brand', () => ({ brand: { name: 'Example Company', markUrl: '/brand/example.svg' } }))
vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({ isLoading: false, ...auth }),
}))

beforeEach(() => {
  auth.isAuthenticated = false
  auth.user = undefined
  auth.loginWithRedirect.mockReset().mockResolvedValue(undefined)
  sessionStorage.clear()
})
afterEach(cleanup)

it('shows the brand and retains sign-in from the invitation route', () => {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(screen.getByRole('link', { name: 'Example Company home' }).getAttribute('href')).toBe('/')
  expect(screen.getByRole('heading', { name: 'Welcome to Example Company' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Example Company home' }).querySelector('img')?.getAttribute('src')).toBe('/brand/example.svg')
  expect(screen.queryByText('Your account')).toBeNull()
  expect(screen.queryByText('Identity')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/invitations/accept' } })
})

it('keeps an invitation through verification and shows acceptance after verification', async () => {
  auth.isAuthenticated = true
  auth.user = { sub: 'test-subject', email: 'member@example.test', email_verified: false }
  sessionStorage.setItem('identity.invitation', 'secret')
  const client = new QueryClient()
  const page = () => (
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={['/invitations/accept']}><App /></MemoryRouter>
    </QueryClientProvider>
  )
  const { rerender } = render(page())

  expect(screen.getByRole('heading', { name: 'Verify your email' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Accept invitation' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Sign in again' }))
  expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { prompt: 'login' },
  })
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')

  auth.user = { ...auth.user, email_verified: true }
  rerender(page())
  expect(screen.getByRole('button', { name: 'Accept invitation' })).toBeTruthy()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
})
