// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { VerificationResult } from './VerificationResult'

afterEach(cleanup)

it('returns to an invitation in the same tab without exposing or changing its secret', () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Email verification complete' })).toBeTruthy()
  expect(redirect).toHaveBeenCalledExactlyOnceWith('/invitations/accept')
  expect(screen.getByRole('link', { name: 'continue' }).getAttribute('href')).toBe('/invitations/accept')
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  sessionStorage.removeItem('identity.invitation')
})

it('returns to onboarding after successful verification without an invitation', () => {
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(redirect).toHaveBeenCalledExactlyOnceWith('/?verification=complete')
  expect(screen.getByRole('link', { name: 'continue' }).getAttribute('href')).toBe('/?verification=complete')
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
