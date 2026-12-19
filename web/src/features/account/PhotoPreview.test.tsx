// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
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
  const result = render(<PhotoPreview subject="user" name={name} />)
  return { ...result, input: result.container.querySelector<HTMLInputElement>('input[type="file"]')! }
}

afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.clearAllMocks() })

it('previews a valid photo locally and releases it on close', () => {
  const { container, input, unmount } = renderPreview('Mary Jane Watson')
  expect(container.querySelector('.MuiAvatar-root')?.textContent).toBe('MW')
  const openFilePicker = vi.spyOn(input, 'click')
  fireEvent.click(screen.getByRole('button', { name: 'Edit photo' }))
  expect(openFilePicker).toHaveBeenCalledOnce()
  fireEvent.change(input, { target: { files: [new File(['image'], 'photo.png', { type: 'image/png' })] } })
  Object.defineProperties(image, { naturalWidth: { value: 512 }, naturalHeight: { value: 512 } })
  act(() => { image.onload?.(new Event('load')) })
  expect(screen.getByAltText('Profile photo preview')).toBeTruthy()
  unmount()
  expect(revoke).toHaveBeenCalledWith('blob:preview')
})

it('uses a generic icon when the name is blank', () => {
  const { container } = renderPreview('   ')
  expect(container.querySelector('[data-testid="AccountCircleOutlinedIcon"]')).toBeTruthy()
})

it('rejects unsupported, oversized, and over-dimensioned photos', () => {
  const { input } = renderPreview()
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
