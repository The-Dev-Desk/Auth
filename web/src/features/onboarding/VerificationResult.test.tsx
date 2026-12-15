// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { VerificationResult } from './VerificationResult'

afterEach(cleanup)

it('redirects a successful verification to sign-in without changing an invitation', () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  const redirect = vi.fn()
  render(<VerificationResult search="?success=true" redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Email verification complete' })).toBeTruthy()
  expect(redirect).toHaveBeenCalledOnce()
  expect(screen.getByRole('link', { name: 'continue to sign in' }).getAttribute('href')).toBe('/?verification=complete')
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  sessionStorage.removeItem('identity.invitation')
})

it('shows a failure without displaying the provider message', () => {
  const redirect = vi.fn()
  render(<VerificationResult search="?success=false&message=private-provider-message" redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Email verification was not completed' })).toBeTruthy()
  expect(screen.getByText(/request another verification email/i)).toBeTruthy()
  expect(screen.queryByText(/private-provider-message/)).toBeNull()
  expect(redirect).not.toHaveBeenCalled()
})

it.each(['', '?success=yes', '?success=true&success=false'])('does not claim success for an ambiguous result: %s', (search) => {
  const redirect = vi.fn()
  render(<VerificationResult search={search} redirect={redirect} />)

  expect(screen.getByRole('heading', { name: 'Verification status unavailable' })).toBeTruthy()
  expect(redirect).not.toHaveBeenCalled()
})
