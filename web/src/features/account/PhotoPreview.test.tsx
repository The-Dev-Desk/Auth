// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError, type ApiRequest } from '../../shared/api'
import { PhotoPreview } from './PhotoPreview'

const revoke = vi.fn()
const create = vi.fn(() => 'blob:preview')
let image: HTMLImageElement

function renderPreview(name: string | null = 'Example') {
  const OriginalURL = URL
  vi.stubGlobal('URL', class extends OriginalURL {
    static createObjectURL = create
    static revokeObjectURL = revoke
  })
  vi.stubGlobal('Image', class {
    constructor() {
      image = document.createElement('img')
      return image
    }
  })
  const api = vi.fn(async (path: string, options?: { method?: string }) => {
    if (path === '/capabilities') return { images: true }
    if (!options?.method) throw new ApiError(404, undefined, 'Not found')
    return { version: null }
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const result = render(<QueryClientProvider client={client}><PhotoPreview api={api as ApiRequest} subject="user" name={name} /></QueryClientProvider>)
  return { ...result, api, input: result.container.querySelector<HTMLInputElement>('input[type="file"]')! }
}

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks() })

it('uploads a valid photo and releases its preview', async () => {
  const { container, input, unmount, api } = renderPreview('Mary Jane Watson')
  await waitFor(() => expect(screen.getByRole('button', { name: 'Edit photo' }).hasAttribute('disabled')).toBe(false))
  expect(container.querySelector('.MuiAvatar-root')?.textContent).toBe('MW')
  const openFilePicker = vi.spyOn(input, 'click')
  fireEvent.click(screen.getByRole('button', { name: 'Edit photo' }))
  expect(openFilePicker).toHaveBeenCalledOnce()
  fireEvent.change(input, { target: { files: [new File(['image'], 'photo.png', { type: 'image/png' })] } })
  Object.defineProperties(image, { naturalWidth: { value: 512 }, naturalHeight: { value: 512 } })
  act(() => { image.onload?.(new Event('load')) })
  await waitFor(() => expect(api).toHaveBeenCalledWith('/me/photo', expect.objectContaining({ method: 'PUT' })))
  await waitFor(() => expect(revoke).toHaveBeenCalledWith('blob:preview'))
  unmount()
  expect(revoke).toHaveBeenCalledWith('blob:preview')
})

it('uses a generic icon when the name is blank', () => {
  const { container } = renderPreview('   ')
  expect(container.querySelector('[data-testid="AccountCircleOutlinedIcon"]')).toBeTruthy()
})

it('rejects unsupported, oversized, and over-dimensioned photos', async () => {
  const { input } = renderPreview()
  await waitFor(() => expect(screen.getByRole('button', { name: 'Edit photo' }).hasAttribute('disabled')).toBe(false))
  fireEvent.change(input, { target: { files: [new File(['x'], 'photo.gif', { type: 'image/gif' })] } })
  expect(screen.getByText(/Choose a JPG/)).toBeTruthy()
  fireEvent.change(input, { target: { files: [new File([new Uint8Array(5_000_001)], 'large.png', { type: 'image/png' })] } })
  expect(screen.getByText(/no larger than 5 MB/)).toBeTruthy()
  fireEvent.change(input, { target: { files: [new File(['x'], 'wide.png', { type: 'image/png' })] } })
  Object.defineProperties(image, { naturalWidth: { value: 4097 }, naturalHeight: { value: 100 } })
  act(() => { image.onload?.(new Event('load')) })
  expect(screen.getByText(/no larger than 4096/)).toBeTruthy()
  expect(revoke).toHaveBeenCalledWith('blob:preview')
})
