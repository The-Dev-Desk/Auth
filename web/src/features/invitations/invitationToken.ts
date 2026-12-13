const storageKey = 'identity.invitation'

export function captureInvitation() {
  if (window.location.pathname !== '/invitations/accept' || !window.location.hash) return
  const token = window.location.hash.slice(1)
  window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
  sessionStorage.setItem(storageKey, token)
}

export function getInvitation() {
  return sessionStorage.getItem(storageKey)
}

export function clearInvitation() {
  sessionStorage.removeItem(storageKey)
}
