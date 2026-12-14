// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { VerifyEmail } from './VerifyEmail'

const auth = vi.hoisted(() => ({
  getAccessTokenSilently: vi.fn(),
  getIdTokenClaims: vi.fn(),
  loginWithRedirect: vi.fn(),
  user: { email: 'member@example.test' },
}))

vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => auth }))

beforeEach(() => {
  vi.resetAllMocks()
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
})
afterEach(cleanup)

it('refreshes the identity and reports when email is still unverified', async () => {
  auth.getIdTokenClaims.mockResolvedValue({ email_verified: false })
  render(<VerifyEmail returnTo="/" />)

  fireEvent.click(screen.getByRole('button', { name: "I've verified my email" }))
  expect(await screen.findByText(/Your email is not verified yet/)).toBeTruthy()
  expect(auth.getAccessTokenSilently).toHaveBeenCalledWith({ cacheMode: 'off' })
})

it('offers a clear recovery when silent authentication fails', async () => {
  auth.getAccessTokenSilently.mockRejectedValue(new Error('login_required'))
  render(<VerifyEmail returnTo="/invitations/accept" />)

  fireEvent.click(screen.getByRole('button', { name: "I've verified my email" }))
  expect(await screen.findByText(/could not check your verification/)).toBeTruthy()
  auth.loginWithRedirect.mockResolvedValue(undefined)
  fireEvent.click(screen.getByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({
    appState: { returnTo: '/invitations/accept' },
    authorizationParams: { prompt: 'login' },
  }))
})

it('does not claim verification succeeded when the claim is missing', async () => {
  auth.getIdTokenClaims.mockResolvedValue({})
  render(<VerifyEmail returnTo="/" />)

  fireEvent.click(screen.getByRole('button', { name: "I've verified my email" }))
  expect(await screen.findByText(/could not confirm your email verification/)).toBeTruthy()
})

it('checks refreshed claims without showing an error for a verified email', async () => {
  auth.getIdTokenClaims.mockResolvedValue({ email_verified: true })
  render(<VerifyEmail returnTo="/" />)

  fireEvent.click(screen.getByRole('button', { name: "I've verified my email" }))
  await waitFor(() => expect(auth.getIdTokenClaims).toHaveBeenCalled())
  expect(screen.queryByRole('alert')).toBeNull()
})
