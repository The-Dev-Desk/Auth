import { notifySessionSwitch } from '../../shared/sessionSwitch'
import { consumeInvitationSwitch, markInvitationSwitch } from './invitationToken'

export async function switchInvitationAccount(logout: () => Promise<void>) {
  try {
    markInvitationSwitch()
    notifySessionSwitch()
    await logout()
  } catch (error) {
    try {
      consumeInvitationSwitch()
    } catch {
      console.warn('Unable to clear the pending invitation switch.')
    }
    throw error
  }
}
