// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { ManagedVerificationResult } from './ManagedVerificationResult'
import { captureVerificationHandoff } from './verificationHandoff'

beforeEach(() => {
  sessionStorage.clear()
  sessionStorage.setItem('identity.verification-handoff', 'opaque-secret')
})
afterEach(() => { cleanup(); vi.restoreAllMocks() })

it('opens the provider ticket without exposing handoff data in the request URL', async () => {
  const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ verified: false, ticket: 'https://auth.example.invalid/verify?ticket=secret' }), { status: 200 },
  ))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)
  await waitFor(() => expect(redirect).toHaveBeenCalledExactlyOnceWith('https://auth.example.invalid/verify?ticket=secret'))
  expect(fetchMock).toHaveBeenCalledWith('/v1/verification-handoffs/resolve', expect.objectContaining({
    method: 'POST', body: JSON.stringify({ credential: 'opaque-secret' }), cache: 'no-store',
  }))
})

it('continues the exact invitation only after the provider reports verification', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ verified: true, subject: 'verified-subject', email: 'person@example.test', invitation: 'invitation-secret' }),
    { status: 200 },
  ))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="?handoff=complete&success=false" redirect={redirect} />)
  await waitFor(() => expect(redirect).toHaveBeenCalledExactlyOnceWith('/invitations/accept?verification=complete'))
  expect(sessionStorage.getItem('identity.invitation')).toBe('invitation-secret')
  expect(JSON.parse(sessionStorage.getItem('identity.verification-result')!)).toEqual({
    subject: 'verified-subject', email: 'person@example.test', invitation: 'invitation-secret',
  })
  expect(sessionStorage.getItem('identity.verification-handoff')).toBeNull()
})

it('does not redirect or switch accounts when a returning handoff remains unverified', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(
    JSON.stringify({ verified: false, ticket: 'https://auth.example.invalid/verify' }), { status: 200 },
  ))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="?handoff=complete&success=true" redirect={redirect} />)
  expect(await screen.findByRole('heading', { name: /we couldn’t verify your email/i })).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
  expect(sessionStorage.getItem('identity.verification-result')).toBeNull()
})

it('does not redirect on an unavailable handoff', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 404 }))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)
  expect(await screen.findByText(/link may have expired/i)).toBeTruthy()
  expect(screen.getByRole('link', { name: /Continue to / }).getAttribute('href')).toBe('/')
  expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull()
  expect(redirect).not.toHaveBeenCalled()
})

it('shows recovery when browser storage is unavailable', async () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('storage unavailable') })
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)
  expect(await screen.findByText(/trouble checking your verification link/i)).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
})

it('retries a temporarily unavailable handoff without losing its credential', async () => {
  const fetchMock = vi.spyOn(globalThis, 'fetch')
    .mockResolvedValueOnce(new Response(null, { status: 503 }))
    .mockResolvedValueOnce(new Response(JSON.stringify({
      verified: true, subject: 'verified-subject', email: 'person@example.test', invitation: null,
    }), { status: 200 }))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)

  expect(await screen.findByText(/trouble checking your verification link/i)).toBeTruthy()
  expect(screen.queryByText(/link may have expired/i)).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
  await waitFor(() => expect(redirect).toHaveBeenCalledExactlyOnceWith('/?verification=complete'))
  expect(fetchMock).toHaveBeenCalledTimes(2)
  expect(fetchMock.mock.calls[1][1]?.body).toBe(JSON.stringify({ credential: 'opaque-secret' }))
})

it('removes the credential from the address even if saving it fails', () => {
  window.history.replaceState(null, '', '/email-verification#opaque-secret')
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('storage unavailable') })
  expect(() => captureVerificationHandoff()).toThrow()
  expect(window.location.hash).toBe('')
  window.history.replaceState(null, '', '/')
})
