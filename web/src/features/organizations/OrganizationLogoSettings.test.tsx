// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { OrganizationLogoSettings } from './OrganizationLogoSettings'

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks() })

it('uploads and removes a logo with the current organization version', async () => {
  const create = vi.fn(() => 'blob:logo')
  const revoke = vi.fn()
  vi.stubGlobal('URL', class extends URL { static createObjectURL = create; static revokeObjectURL = revoke })
  let logo: Blob | null = null
  const api = vi.fn(async (path: string, options?: { method?: string; body?: Blob }) => {
    if (path === '/capabilities') return { images: true }
    if (options?.method === 'PUT') { logo = options.body!; return { version: 8 } }
    if (options?.method === 'DELETE') { logo = null; return { version: 9 } }
    if (logo) return logo
    throw new ApiError(404, undefined, 'Not found')
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const component = (version: number) => <QueryClientProvider client={client}>
    <OrganizationLogoSettings api={api as ApiRequest} subject="user" organizationId="org" version={version} />
  </QueryClientProvider>
  const { container, rerender, unmount } = render(component(7))
  const upload = await screen.findByRole('button', { name: 'Upload logo' })
  await waitFor(() => expect(upload.hasAttribute('disabled')).toBe(false))
  const input = container.querySelector<HTMLInputElement>('input[type="file"]')!
  fireEvent.change(input, { target: { files: [new File(['x'], 'bad.gif', { type: 'image/gif' })] } })
  expect(screen.getByText(/Choose a JPG/)).toBeTruthy()
  const file = new File(['image'], 'logo.png', { type: 'image/png' })
  fireEvent.change(input, { target: { files: [file] } })
  await waitFor(() => expect(api).toHaveBeenCalledWith('/organizations/org/logo',
    expect.objectContaining({ method: 'PUT', body: file, tenantId: 'org', expectedVersion: 7 })))
  expect(await screen.findByAltText('Organization logo')).toBeTruthy()
  rerender(component(8))
  fireEvent.click(screen.getByRole('button', { name: 'Remove logo' }))
  await waitFor(() => expect(api).toHaveBeenCalledWith('/organizations/org/logo',
    expect.objectContaining({ method: 'DELETE', tenantId: 'org', expectedVersion: 8 })))
  await waitFor(() => expect(screen.queryByAltText('Organization logo')).toBeNull())
  unmount()
  expect(revoke).toHaveBeenCalledWith('blob:logo')
})
