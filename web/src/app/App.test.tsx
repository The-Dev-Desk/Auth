// @vitest-environment jsdom
import { fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { expect, it, vi } from 'vitest'
import { App } from './App'

const { loginWithRedirect } = vi.hoisted(() => ({ loginWithRedirect: vi.fn() }))
vi.mock('../brand', () => ({ brand: { name: 'Example Company', markUrl: '/brand/example.svg' } }))
vi.mock('@auth0/auth0-react', () => ({
  useAuth0: () => ({
    isLoading: false,
    isAuthenticated: false,
    getAccessTokenSilently: vi.fn(),
    loginWithRedirect,
  }),
}))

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
  expect(loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/invitations/accept' } })
})
