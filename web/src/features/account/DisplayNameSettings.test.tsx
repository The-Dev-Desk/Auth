// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { DisplayNameSettings } from './DisplayNameSettings'

afterEach(cleanup)

function renderSettings(api: ApiRequest) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(<QueryClientProvider client={client}><MemoryRouter><DisplayNameSettings api={api} subject="user" /></MemoryRouter></QueryClientProvider>)
}

it('does not request provider data when display name editing is disabled', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string) => {
    calls(path)
    return { displayName: false } as T
  }
  renderSettings(api)
  expect(await screen.findByText(/not enabled/)).toBeTruthy()
  expect(calls).not.toHaveBeenCalledWith('/me/display-name')
})

it('saves a user-controlled name and confirms the provider result', async () => {
  const calls = vi.fn()
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    calls(path, options)
    if (path === '/capabilities') return { displayName: true } as T
    if (options?.method === 'PUT') return { displayName: 'New name' } as T
    return { displayName: null } as T
  }
  renderSettings(api)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Display name' }), { target: { value: '  New name  ' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save display name' }))
  expect(await screen.findByText('Display name updated.')).toBeTruthy()
  expect(calls).toHaveBeenCalledWith('/me/display-name', { method: 'PUT', body: { displayName: 'New name' } })
  expect((screen.getByRole('textbox', { name: 'Display name' }) as HTMLInputElement).value).toBe('New name')
})

it('surfaces provider errors without claiming a successful update', async () => {
  const api: ApiRequest = async <T,>(path: string, options?: Parameters<ApiRequest>[1]) => {
    if (path === '/capabilities') return { displayName: true } as T
    if (options?.method === 'PUT') throw new ApiError(503, 'urn:identity:errors:identity-provider-unavailable', 'Identity provider unavailable')
    return { displayName: 'Old name' } as T
  }
  renderSettings(api)
  fireEvent.change(await screen.findByRole('textbox', { name: 'Display name' }), { target: { value: 'New name' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save display name' }))
  await waitFor(() => expect(screen.getByText('Identity provider unavailable')).toBeTruthy())
  expect(screen.queryByText('Display name updated.')).toBeNull()
})
