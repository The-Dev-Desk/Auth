import { clearInvitation, setInvitation } from '../invitations/invitationToken'

const credentialKey = 'identity.verification-handoff'
const resultKey = 'identity.verification-result'

export type VerifiedHandoff = { subject: string; email: string; invitation: string | null }

export function captureVerificationHandoff() {
  if (window.location.pathname !== '/email-verification' || !window.location.hash) return
  const credential = window.location.hash.slice(1)
  window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
  sessionStorage.setItem(credentialKey, credential)
}

export function getHandoffCredential() {
  return sessionStorage.getItem(credentialKey)
}

export function completeHandoff(result: VerifiedHandoff) {
  if (result.invitation) setInvitation(result.invitation)
  else clearInvitation()
  sessionStorage.setItem(resultKey, JSON.stringify(result))
  sessionStorage.removeItem(credentialKey)
}

export function getVerifiedHandoff(): VerifiedHandoff | null {
  const raw = sessionStorage.getItem(resultKey)
  if (!raw) return null
  try {
    const data: unknown = JSON.parse(raw)
    if (data && typeof data === 'object' && 'subject' in data && typeof data.subject === 'string' &&
        'email' in data && typeof data.email === 'string' && 'invitation' in data &&
        (data.invitation === null || typeof data.invitation === 'string'))
      return { subject: data.subject, email: data.email, invitation: data.invitation }
  } catch {
    // An invalid saved result cannot authorize continuing an account switch.
  }
  throw new Error('Invalid verification handoff')
}

export function clearVerifiedHandoff() {
  sessionStorage.removeItem(resultKey)
}
