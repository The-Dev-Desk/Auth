// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { VerificationResult } from './VerificationResult'
import { invitationVerificationChannel } from '../invitations/invitationToken'

beforeEach(() => sessionStorage.clear())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

it('returns to an invitation in the same tab without exposing or changing its secret', () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Email verification complete' })).toBeTruthy()
  expect(redirect).toHaveBeenCalledExactlyOnceWith('/invitations/accept?verification=complete')
  expect(screen.getByRole('link', { name: 'continue' }).getAttribute('href')).toBe('/invitations/accept?verification=complete')
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  sessionStorage.removeItem('identity.invitation')
})

it('returns to onboarding after successful verification without an invitation', async () => {
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  await waitFor(() => expect(redirect).toHaveBeenCalledExactlyOnceWith('/?verification=complete'))
  expect(screen.getByRole('link', { name: 'continue' }).getAttribute('href')).toBe('/?verification=complete')
})

it('continues to sign-in when cross-tab messaging is unavailable', () => {
  vi.stubGlobal('BroadcastChannel', undefined)
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(redirect).toHaveBeenCalledExactlyOnceWith('/?verification=complete')
})

it('continues to sign-in and reports when the browser blocks cross-tab messaging', () => {
  vi.stubGlobal('BroadcastChannel', class {
    constructor() { throw new DOMException('Blocked', 'SecurityError') }
  })
  const warning = vi.spyOn(console, 'warn').mockImplementation(() => {})
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(redirect).toHaveBeenCalledExactlyOnceWith('/?verification=complete')
  expect(warning).toHaveBeenCalledWith('Cross-tab invitation notifications are unavailable.', 'SecurityError')
})

it('directs the recipient back to an open invitation tab without transferring its secret', async () => {
  const invitationTab = new BroadcastChannel(invitationVerificationChannel)
  const messages: unknown[] = []
  invitationTab.onmessage = (event: MessageEvent<unknown>) => {
    messages.push(event.data)
    if (event.data === 'verification-complete') invitationTab.postMessage('invitation-pending')
  }
  const redirect = vi.fn()
  try {
    render(<VerificationResult search="?success=true" redirect={redirect} />)

    expect(await screen.findByText(/return to your invitation tab/i)).toBeTruthy()
    await new Promise((resolve) => setTimeout(resolve, 600))
    expect(redirect).not.toHaveBeenCalled()
    expect(messages).toEqual(['verification-complete'])
    expect(sessionStorage.getItem('identity.invitation')).toBeNull()
  } finally {
    invitationTab.close()
  }
})

it('shows a failure without displaying the provider message', () => {
  const redirect = vi.fn()
  render(<VerificationResult search="?success=false&message=private-provider-message" redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Email verification was not completed' })).toBeTruthy()
  expect(screen.getByText(/request another verification email/i)).toBeTruthy()
  expect(screen.getByRole('link', { name: 'Continue to the app' }).getAttribute('href')).toBe('/')
  expect(screen.queryByText(/private-provider-message/)).toBeNull()
  expect(redirect).not.toHaveBeenCalled()
})

it('keeps the invitation available when verification fails', () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  render(<VerificationResult search="?success=false" />)
  expect(screen.getByRole('link', { name: 'Continue to the app' }).getAttribute('href')).toBe('/invitations/accept')
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  sessionStorage.removeItem('identity.invitation')
})

it.each(['', '?success=yes', '?success=true&success=false'])('does not claim success for an ambiguous result: %s', (search) => {
  const redirect = vi.fn()
  render(<VerificationResult search={search} redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Verification status unavailable' })).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
})
