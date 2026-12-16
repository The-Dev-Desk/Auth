// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from '@testing-library/react'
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
  expect(await screen.findByText(/unable to continue verification/i)).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
  expect(sessionStorage.getItem('identity.verification-result')).toBeNull()
})

it('does not redirect on an unavailable handoff', async () => {
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 404 }))
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)
  expect(await screen.findByText(/unable to continue verification/i)).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
})

it('shows recovery when browser storage is unavailable', async () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('storage unavailable') })
  const redirect = vi.fn()
  render(<ManagedVerificationResult search="" redirect={redirect} />)
  expect(await screen.findByText(/unable to continue verification/i)).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
})

it('removes the credential from the address even if saving it fails', () => {
  window.history.replaceState(null, '', '/email-verification#opaque-secret')
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('storage unavailable') })
  expect(() => captureVerificationHandoff()).toThrow()
  expect(window.location.hash).toBe('')
  window.history.replaceState(null, '', '/')
})
