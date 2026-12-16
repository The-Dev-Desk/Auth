const storageKey = 'identity.invitation'
const switchKey = 'identity.invitation-switch'

export function captureInvitation() {
  if (window.location.pathname !== '/invitations/accept' || !window.location.hash) return
  const token = window.location.hash.slice(1)
  window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
  sessionStorage.setItem(storageKey, token)
}

export function getInvitation() {
  return sessionStorage.getItem(storageKey)
}

export function setInvitation(token: string) {
  sessionStorage.setItem(storageKey, token)
}

export function clearInvitation() {
  sessionStorage.removeItem(storageKey)
  sessionStorage.removeItem(switchKey)
}

export function markInvitationSwitch() {
  sessionStorage.setItem(switchKey, '1')
}

export function consumeInvitationSwitch() {
  const pending = sessionStorage.getItem(switchKey) === '1'
  sessionStorage.removeItem(switchKey)
  return pending && Boolean(getInvitation())
}
