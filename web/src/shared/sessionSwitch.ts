const sessionSwitchKey = 'identity.session-switch'
let ownSwitchRevision: string | null = null

export function notifySessionSwitch() {
  const revision = crypto.randomUUID()
  localStorage.setItem(sessionSwitchKey, revision)
  ownSwitchRevision = revision
}

export function watchSessionSwitch(onSwitch: () => void, onUnavailable: () => void) {
  let revision = localStorage.getItem(sessionSwitchKey)
  const check = () => {
    let current: string | null
    try {
      current = localStorage.getItem(sessionSwitchKey)
    } catch {
      onUnavailable()
      return
    }
    if (current !== revision) {
      revision = current
      if (current !== ownSwitchRevision) onSwitch()
    }
  }
  const onStorage = (event: StorageEvent) => {
    if (event.key === sessionSwitchKey) check()
  }
  window.addEventListener('storage', onStorage)
  document.addEventListener('visibilitychange', check)
  return () => {
    window.removeEventListener('storage', onStorage)
    document.removeEventListener('visibilitychange', check)
  }
}
