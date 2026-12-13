// @vitest-environment jsdom
import { beforeEach, expect, it } from 'vitest'
import { captureInvitation, clearInvitation, getInvitation } from './invitationToken'

beforeEach(() => {
  sessionStorage.clear()
  history.replaceState({}, '', '/')
})

it('removes the invitation fragment before retaining it across sign-in', () => {
  history.replaceState({}, '', '/invitations/accept#invitation-secret')
  captureInvitation()
  expect(location.hash).toBe('')
  expect(getInvitation()).toBe('invitation-secret')
  clearInvitation()
  expect(getInvitation()).toBeNull()
})

it('does not capture unrelated URL fragments', () => {
  history.replaceState({}, '', '/#unrelated')
  captureInvitation()
  expect(getInvitation()).toBeNull()
})
