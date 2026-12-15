// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, expect, it, vi } from 'vitest'
import { OrganizationId } from './OrganizationId'

const id = '12345678-1234-1234-1234-123456789abc'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

it('displays a shortened ID and copies the full ID', async () => {
  const writeText = vi.fn().mockResolvedValue(undefined)
  vi.stubGlobal('navigator', { clipboard: { writeText } })
  render(<OrganizationId id={id} />)

  expect(screen.getByText('ID: 12345678…9abc')).toBeTruthy()
  expect(screen.getByLabelText(`Organization ID: ${id}`)).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: `Copy organization ID ${id}` }))
  await waitFor(() => expect(writeText).toHaveBeenCalledWith(id))
  expect((await screen.findByRole('status')).textContent).toBe('Copied')
})

it('reports clipboard failures', async () => {
  vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockRejectedValue(new Error('denied')) } })
  render(<OrganizationId id={id} />)

  fireEvent.click(screen.getByRole('button', { name: `Copy organization ID ${id}` }))
  expect((await screen.findByRole('alert')).textContent).toContain(id)
})

it('has no detectable accessibility violations', async () => {
  const { container } = render(<OrganizationId id={id} />)
  const results = await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })
  expect(results.violations).toEqual([])
})
