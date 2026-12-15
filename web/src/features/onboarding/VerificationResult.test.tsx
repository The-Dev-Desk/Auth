// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { VerificationResult } from './VerificationResult'

afterEach(cleanup)

it('explains how to resume in the original app tab after verification', () => {
  sessionStorage.setItem('identity.invitation', 'secret')
  render(<VerificationResult search="?success=true" />)

  expect(screen.getByRole('heading', { name: 'Email verification complete' })).toBeTruthy()
  expect(screen.getByText(/Return to the app tab where you started/)).toBeTruthy()
  expect(screen.queryByText(/I've verified my email/)).toBeNull()
  expect(sessionStorage.getItem('identity.invitation')).toBe('secret')
  sessionStorage.removeItem('identity.invitation')
})

it('shows a failure without displaying the provider message', () => {
  render(<VerificationResult search="?success=false&message=private-provider-message" />)

  expect(screen.getByRole('heading', { name: 'Email verification was not completed' })).toBeTruthy()
  expect(screen.getByText(/request another verification email/i)).toBeTruthy()
  expect(screen.queryByText(/private-provider-message/)).toBeNull()
})

it.each(['', '?success=yes', '?success=true&success=false'])('does not claim success for an ambiguous result: %s', (search) => {
  render(<VerificationResult search={search} />)

  expect(screen.getByRole('heading', { name: 'Verification status unavailable' })).toBeTruthy()
})
