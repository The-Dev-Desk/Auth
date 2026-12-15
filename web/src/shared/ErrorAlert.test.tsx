// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError } from './api'
import { ErrorAlert } from './ErrorAlert'

vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => ({}) }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.useRealTimers() })

it('explains the retry delay and enables an explicit retry only after it expires', () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date('2026-01-01T00:00:00Z'))
  const retry = vi.fn()
  render(<MemoryRouter><ErrorAlert error={new ApiError(429, undefined, 'Too many requests', Date.now() + 3000)} onRetry={retry} /></MemoryRouter>)
  expect(screen.getByText(`Too many requests. Please try again after ${new Date(Date.now() + 3000).toLocaleTimeString()}.`)).toBeTruthy()
  const button = screen.getByRole('button', { name: 'Try again' })
  expect(button.hasAttribute('disabled')).toBe(true)
  act(() => vi.advanceTimersByTime(3000))
  expect(screen.getByText('You can try again now.')).toBeTruthy()
  expect(button.hasAttribute('disabled')).toBe(false)
  expect(retry).not.toHaveBeenCalled()
  fireEvent.click(button)
  expect(retry).toHaveBeenCalledOnce()
})

it('enables retry if the deadline passes before the effect runs', () => {
  const now = Date.now()
  vi.spyOn(Date, 'now').mockReturnValueOnce(now).mockReturnValue(now + 2000)
  render(<MemoryRouter><ErrorAlert error={new ApiError(429, undefined, 'Too many requests', now + 1000)} onRetry={() => {}} /></MemoryRouter>)
  expect(screen.getByRole('button', { name: 'Try again' }).hasAttribute('disabled')).toBe(false)
})
