// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import type { ApiRequest } from '../../shared/api'
import { SsoSetup } from './SsoSetup'

vi.mock('@auth0/auth0-react', () => ({ useAuth0: () => ({}) }))
afterEach(cleanup)

function setup(api: ApiRequest) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={client}><MemoryRouter><SsoSetup api={api} subject="user" organizationId="org" /></MemoryRouter></QueryClientProvider>)
}

it('requests a private organization-scoped link and opens it without a referrer', async () => {
  const mock = vi.fn(async (_path: string, options?: Parameters<ApiRequest>[1]) => options?.method
    ? { ticket: 'https://identity.example.test/setup?ticket=private' } : { status: 'not-configured' })
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mock(path, options) as T
  setup(api)
  fireEvent.click(await screen.findByRole('button', { name: 'Set up SSO' }))
  const link = await screen.findByRole('link', { name: 'Open setup assistant' })
  expect(mock).toHaveBeenCalledWith('/organizations/org/sso/setup', { method: 'POST', tenantId: 'org' })
  expect(link.getAttribute('href')).toBe('https://identity.example.test/setup?ticket=private')
  expect(link.getAttribute('rel')).toContain('noreferrer')
  expect(screen.queryByText(/ticket=private/)).toBeNull()
})

it('rejects unsafe links and shows provider errors', async () => {
  const api: ApiRequest = async <T,>(_path: string, options?: Parameters<ApiRequest>[1]) =>
    (options?.method ? { ticket: 'http://identity.example.test/setup' } : { status: 'not-configured' }) as T
  setup(api)
  fireEvent.click(await screen.findByRole('button', { name: 'Set up SSO' }))
  await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
  expect(screen.queryByRole('link', { name: 'Open setup assistant' })).toBeNull()
})

it('requires confirmation before disabling application SSO access', async () => {
  const mock = vi.fn(async (_path: string, options?: Parameters<ApiRequest>[1]) =>
    ({ status: options?.method === 'POST' ? 'disabled' : 'active' }))
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => await mock(path, options) as T
  setup(api)
  fireEvent.click(await screen.findByRole('button', { name: 'Disable SSO access' }))
  expect(mock).not.toHaveBeenCalledWith('/organizations/org/sso/disable', expect.anything())
  const dialog = screen.getByRole('dialog', { name: 'Disable SSO access?' })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Disable SSO access' }))
  await waitFor(() => expect(mock).toHaveBeenCalledWith('/organizations/org/sso/disable', { method: 'POST', tenantId: 'org' }))
})

it('allows retrying revocation after disabling access succeeds but the provider fails', async () => {
  let disabled = false
  let attempts = 0
  const api: ApiRequest = async <T,>(_path: string, options?: Parameters<ApiRequest>[1]) => {
    if (options?.method === 'POST') {
      disabled = true
      if (++attempts === 1) throw new Error('Setup session revocation needs retrying')
    }
    return { status: disabled ? 'disabled' : 'active' } as T
  }
  setup(api)
  fireEvent.click(await screen.findByRole('button', { name: 'Disable SSO access' }))
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Disable SSO access' }))
  expect(await screen.findByText(/revocation needs retrying/)).toBeTruthy()
  fireEvent.click(await screen.findByRole('button', { name: 'Retry setup session revocation' }))
  await waitFor(() => expect(attempts).toBe(2))
})
