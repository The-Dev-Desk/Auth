// @vitest-environment jsdom
import { act, cleanup, renderHook } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { usePagedSearch } from './usePagedSearch'

afterEach(() => { cleanup(); vi.useRealTimers() })

it('debounces typing for 400ms and resets the cursor when the search changes', () => {
  vi.useFakeTimers()
  const { result } = renderHook(() => usePagedSearch())
  act(() => result.current.next('next'))
  act(() => result.current.setInput(' a '))
  act(() => vi.advanceTimersByTime(300))
  act(() => result.current.setInput(' alex '))
  act(() => vi.advanceTimersByTime(399))
  expect(result.current.search).toBe('')
  expect(result.current.isDebouncing).toBe(true)
  act(() => vi.advanceTimersByTime(1))
  expect(result.current.search).toBe('alex')
  expect(result.current.cursor).toBeNull()
  expect(result.current.hasPrevious).toBe(false)
  expect(result.current.isDebouncing).toBe(false)
  act(() => result.current.setInput(''))
  act(() => vi.advanceTimersByTime(400))
  expect(result.current.search).toBe('')
})
