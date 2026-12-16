// @vitest-environment jsdom
import { expect, it, vi } from 'vitest'
import { notifySessionSwitch, watchSessionSwitch } from './sessionSwitch'

it('notifies other tabs and detects a missed notification on resume', () => {
  localStorage.clear()
  const onSwitch = vi.fn()
  const stop = watchSessionSwitch(onSwitch, vi.fn())
  try {
    localStorage.setItem('identity.session-switch', 'another-window')
    window.dispatchEvent(new StorageEvent('storage', { key: 'identity.session-switch' }))
    expect(onSwitch).toHaveBeenCalledTimes(1)
    localStorage.setItem('identity.session-switch', 'another-switch')
    document.dispatchEvent(new Event('visibilitychange'))
    expect(onSwitch).toHaveBeenCalledTimes(2)
    document.dispatchEvent(new Event('visibilitychange'))
    expect(onSwitch).toHaveBeenCalledTimes(2)
  } finally {
    stop()
    localStorage.clear()
  }
})

it('does not treat its own switch notification as a switch from another tab', () => {
  localStorage.clear()
  const onSwitch = vi.fn()
  const stop = watchSessionSwitch(onSwitch, vi.fn())
  try {
    notifySessionSwitch()
    document.dispatchEvent(new Event('visibilitychange'))
    expect(onSwitch).not.toHaveBeenCalled()
    localStorage.setItem('identity.session-switch', 'another-window')
    document.dispatchEvent(new Event('visibilitychange'))
    expect(onSwitch).toHaveBeenCalledOnce()
  } finally {
    stop()
    localStorage.clear()
  }
})
