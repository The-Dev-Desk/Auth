// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { pendingRequest } from './idempotency'

beforeEach(() => sessionStorage.clear())
afterEach(() => vi.useRealTimers())

it('reuses the original key and body even after another request is attempted', () => {
  const first = pendingRequest('invite', 'one', () => ({ expiry: 'original' }))
  pendingRequest('invite', 'two', () => ({ expiry: 'other' }))
  const retry = pendingRequest('invite', 'one', () => ({ expiry: 'changed' }))
  expect(retry.key).toBe(first.key)
  expect(retry.body).toEqual({ expiry: 'original' })
})

it('does not silently retry after the safe idempotency window', () => {
  vi.useFakeTimers()
  pendingRequest('org', 'name', () => ({ name: 'name' }))
  vi.advanceTimersByTime(23 * 60 * 60 * 1000)
  expect(() => pendingRequest('org', 'name', () => ({ name: 'name' }))).toThrow('too old to retry safely')
})
