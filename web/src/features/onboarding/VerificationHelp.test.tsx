// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { VerificationHelp } from './VerificationHelp'

const auth = vi.hoisted(() => ({
  getAccessTokenSilently: vi.fn(),
  loginWithRedirect: vi.fn(),
}))
vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => auth }))

beforeEach(() => {
  vi.resetAllMocks()
  auth.getAccessTokenSilently.mockResolvedValue('access-token')
})
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

function renderHelp() {
  render(<MemoryRouter initialEntries={['/invitations/accept']}><VerificationHelp action="accepting this invitation" /></MemoryRouter>)
}

it('requests a verification job without sending identity fields or claiming delivery', async () => {
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 202 }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/delivery is not guaranteed/i)).toBeTruthy()
  expect(fetchMock).toHaveBeenCalledWith('/v1/me/verification-email', expect.objectContaining({
    method: 'POST', headers: { Authorization: 'Bearer access-token' },
  }))
  expect(fetchMock.mock.calls[0][1]?.body).toBeUndefined()
})

it.each([
  [429, /wait before requesting/i],
  [503, /currently unavailable.*contact support/i],
])('explains when verification email requests return %s', async (status, message) => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(message)).toBeTruthy()
})

it('reports a network failure without claiming delivery', async () => {
  vi.spyOn(globalThis, 'fetch').mockRejectedValue(new Error('network error'))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByText(/unable to request a verification email/i)).toBeTruthy()
  expect(screen.queryByText(/request was accepted/i)).toBeNull()
})

it('offers sign-in recovery when requesting a verification email requires interaction', async () => {
  auth.getAccessTokenSilently.mockRejectedValue(Object.assign(new Error('Consent required'), { error: 'consent_required' }))
  auth.loginWithRedirect.mockResolvedValue(undefined)
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Sign in again' }))
  await waitFor(() => expect(auth.loginWithRedirect).toHaveBeenCalledWith({ appState: { returnTo: '/invitations/accept' } }))
})

it('offers sign-in recovery when the verification email request is unauthorized', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 401 }))
  renderHelp()
  fireEvent.click(screen.getByRole('button', { name: 'Request another email' }))
  expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeTruthy()
})

it('tells a new user to open the verification email and offers resend', () => {
  render(<MemoryRouter><VerificationHelp action="creating your organization" signup /></MemoryRouter>)
  expect(screen.getByText(/open the verification link/i)).toBeTruthy()
  expect(screen.getByRole('button', { name: 'Request another email' })).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Continue' }).getAttribute('href')).toBe('/?verification=complete')
})

it('shows which inbox to check when the signed-in email is known', () => {
  render(<MemoryRouter><VerificationHelp action="creating your organization" signup email="person@example.test" /></MemoryRouter>)
  expect(screen.getByText('Check person@example.test for your verification link, then continue.')).toBeTruthy()
})
