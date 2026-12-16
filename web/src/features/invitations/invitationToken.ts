const storageKey = 'identity.invitation'

export const invitationVerificationChannel = 'identity.invitation-verification'

export function openInvitationVerificationChannel() {
  if (typeof BroadcastChannel === 'undefined') return null
  try {
    return new BroadcastChannel(invitationVerificationChannel)
  } catch (error) {
    if (error instanceof DOMException && (error.name === 'SecurityError' || error.name === 'NotSupportedError')) {
      console.warn('Cross-tab invitation notifications are unavailable.', error.name)
      return null
    }
    throw error
  }
}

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
