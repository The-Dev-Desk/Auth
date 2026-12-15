// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { OrganizationAdministration } from './OrganizationAdministration'

vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => ({}) }))
afterEach(() => { cleanup(); sessionStorage.clear() })

const permissions = ['organization.write', 'membership.read', 'membership.write', 'user.write', 'user.delete', 'invitation.read', 'invitation.write', 'audit.read']
const roles = [{ id: 'owner', code: 'Owner', permissions }, { id: 'user', code: 'User', permissions: [] }, { id: 'admin', code: 'Admin', permissions: [] }]
const users = [{ id: 'user-1', displayName: 'Alex', email: 'alex@example.test', status: 'active', version: 3 }]
const organization = { id: 'org', name: 'Example', membershipId: 'owner-member', role: 'Owner' }

function setup(grants = permissions, mutationError?: ApiError, roleCatalog = roles, currentRole = 'Owner') {
  const mockApi = vi.fn(async (path: string, options?: Parameters<ApiRequest>[1]) => {
    if (options?.method) {
      if (mutationError) throw mutationError
      return {}
    }
    if (path === '/organizations/org') return { id: 'org', name: 'Example', version: 2 }
    if (path.startsWith('/users?')) return { items: users, nextCursor: null }
    if (path.startsWith('/memberships?')) return { items: [{ id: 'member-1', userId: 'user-1', role: 'User', isActive: true, version: 3 }], nextCursor: null }
    if (path.startsWith('/invitations?')) return { items: [{ id: 'invite-1', email: 'invited@example.test', role: 'User', status: 'pending', expiresAt: '2099-01-01T00:00:00Z', version: 5 }], nextCursor: null }
    if (path.startsWith('/audit-records?')) return { items: [{ id: 'audit-1', action: 'membership.removed', actorType: 'user', actorId: 'actor', targetType: 'membership', targetId: 'target', occurredAt: '2026-01-01T00:00:00Z', reason: null }], nextCursor: null }
    throw new Error(`Unexpected request: ${path}`)
  })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mockApi(path, options) as T
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <OrganizationAdministration api={api} subject="subject" organization={{ ...organization, role: currentRole }} users={users} roles={roleCatalog}
          permissions={grants} invitationsEnabled />
      </MemoryRouter>
    </QueryClientProvider>,
  )
  return mockApi
}

it('renames and transfers ownership with resource versions and confirmation', async () => {
  const api = setup()
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'New name' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save organization name' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/organizations/org', expect.objectContaining({
    method: 'PATCH', tenantId: 'org', expectedVersion: 2, body: { name: 'New name' },
  })))
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'New owner' }))
  fireEvent.click(await screen.findByRole('option', { name: 'alex@example.test' }))
  fireEvent.change(screen.getByRole('textbox', { name: 'Transfer reason' }), { target: { value: 'New administrator' } })
  fireEvent.click(screen.getByRole('button', { name: 'Transfer ownership' }))
  const dialog = screen.getByRole('dialog')
  expect(within(dialog).getByText(/your role becomes Admin/)).toBeTruthy()
  fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/organizations/org/ownership-transfers', expect.objectContaining({
    method: 'POST', expectedVersion: 2, body: { newOwnerUserId: 'user-1', reason: 'New administrator' },
  })))
})

it('updates a member role using the membership version without offering name editing', async () => {
  const api = setup()
  expect(screen.queryByRole('button', { name: 'Edit name' })).toBeNull()
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'Role for alex@example.test' }))
  expect(screen.queryByRole('option', { name: 'Owner' })).toBeNull()
  fireEvent.click(screen.getByRole('option', { name: 'Admin' }))
  fireEvent.click(screen.getByRole('button', { name: 'Change role' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/memberships/member-1', expect.objectContaining({
    method: 'PATCH', expectedVersion: 3, body: { roleCode: 'Admin' },
  })))
})

it('confirms removal and explains owner protection', async () => {
  const api = setup(permissions, new ApiError(409, 'urn:identity:errors:membership-protected', 'Membership cannot be removed'))
  fireEvent.click(await screen.findByRole('button', { name: 'Remove alex@example.test' }))
  expect(api).not.toHaveBeenCalledWith('/memberships/member-1', expect.anything())
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/memberships/member-1', expect.objectContaining({
    method: 'DELETE', tenantId: 'org', expectedVersion: 3,
  })))
  expect(await screen.findByText(/organization owner cannot be removed/)).toBeTruthy()
})

it('lists audit events and confirms invitation revocation', async () => {
  const api = setup()
  expect(await screen.findByText(/membership.removed/)).toBeTruthy()
  fireEvent.click(await screen.findByRole('button', { name: 'Revoke invited@example.test' }))
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations/invite-1/revoke', expect.objectContaining({
    method: 'POST', tenantId: 'org', expectedVersion: 5,
  })))
})

it('requests pending invitations by default and switches to history', async () => {
  const api = setup()
  await screen.findByRole('button', { name: 'Revoke invited@example.test' })
  expect(api).toHaveBeenCalledWith('/invitations?pageSize=25&view=pending', { tenantId: 'org' })
  fireEvent.click(screen.getByRole('tab', { name: 'History' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations?pageSize=25&view=history', { tenantId: 'org' }))
})

it('confirms that resend replaces the link and uses a versioned idempotent request', async () => {
  const api = setup()
  fireEvent.click(await screen.findByRole('button', { name: 'Resend invited@example.test' }))
  const dialog = screen.getByRole('dialog')
  expect(within(dialog).getByText(/previous link will stop working/i)).toBeTruthy()
  fireEvent.click(within(dialog).getByRole('button', { name: 'Resend invitation' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/invitations/invite-1/resend', expect.objectContaining({
    method: 'POST', tenantId: 'org', expectedVersion: 5, idempotencyKey: expect.any(String),
  })))
  expect(await screen.findByText(/Replacement invitation queued/)).toBeTruthy()
})

it('warns about conditional permanent deletion before confirming an archive', async () => {
  const api = setup()
  fireEvent.click(await screen.findByRole('button', { name: 'Archive organization' }))
  const dialog = screen.getByRole('dialog')
  expect(within(dialog).getByText(/If automatic deletion is enabled.*permanent deletion after 30 days/)).toBeTruthy()
  expect(within(dialog).getByRole('button', { name: 'Confirm' }).hasAttribute('disabled')).toBe(true)
  fireEvent.change(within(dialog).getByRole('textbox', { name: 'Type the organization name to confirm' }), { target: { value: 'Example' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/organizations/org/archive', expect.objectContaining({
    method: 'POST', tenantId: 'org', expectedVersion: 2,
  })))
})

it('does not request or show administration without the relevant grants', () => {
  const api = setup([])
  expect(screen.queryByRole('heading', { name: 'Organization settings' })).toBeNull()
  expect(screen.queryByRole('heading', { name: 'Manage members' })).toBeNull()
  expect(screen.queryByRole('heading', { name: 'Invitations' })).toBeNull()
  expect(screen.queryByRole('heading', { name: 'Audit history' })).toBeNull()
  expect(api).not.toHaveBeenCalled()
})

it('allows an Admin to rename but does not offer archival', async () => {
  setup(['organization.write'], undefined, roles, 'Admin')
  expect(await screen.findByRole('textbox', { name: 'Organization name' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: 'Archive organization' })).toBeNull()
})

it('only offers roles whose permissions the actor can delegate', async () => {
  setup(['membership.read', 'membership.write'], undefined, [
    { id: 'user', code: 'User', permissions: [] },
    { id: 'admin', code: 'Admin', permissions: ['user.delete'] },
    { id: 'owner', code: 'Owner', permissions: [] },
  ])
  fireEvent.mouseDown(await screen.findByRole('combobox', { name: 'Role for alex@example.test' }))
  expect(screen.getByRole('option', { name: 'User' })).toBeTruthy()
  expect(screen.queryByRole('option', { name: 'Admin' })).toBeNull()
  expect(screen.queryByRole('option', { name: 'Owner' })).toBeNull()
})

it('explains a concurrent update instead of silently retrying', async () => {
  const api = setup(permissions, new ApiError(412, 'urn:identity:errors:precondition-failed', 'Resource version changed'))
  fireEvent.change(await screen.findByRole('textbox', { name: 'Organization name' }), { target: { value: 'New name' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save organization name' }))
  expect(await screen.findByText(/information has changed.*Refresh the page/)).toBeTruthy()
  expect(api.mock.calls.filter(([path, options]) => path === '/organizations/org' && options?.method === 'PATCH')).toHaveLength(1)
})
