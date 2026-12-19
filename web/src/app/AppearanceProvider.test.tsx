// @vitest-environment jsdom
import { Box, Button, Chip, TextField, Typography } from '@mui/material'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { AppearanceProvider } from './AppearanceProvider'
import { useAppearance } from './appearanceContext'

function Example() {
  const { appearance, setAppearance, error } = useAppearance()
  return <Box data-testid="surface" sx={{ bgcolor: 'background.default', color: 'text.primary' }}>
    <span>{appearance}</span>
    <Button onClick={() => setAppearance('dark')}>Dark</Button>
    {error && <span>{error}</span>}
  </Box>
}

afterEach(() => { cleanup(); localStorage.clear(); vi.restoreAllMocks() })

it('keeps secondary text, controls and floating labels readable in both appearances', () => {
  render(<AppearanceProvider><Example />
    <Typography variant="body2">Supporting text</Typography>
    <TextField label="Organization name" defaultValue="Example" helperText="Helpful text" />
    <Button size="small">Small action</Button>
    <Chip label="Owner" />
  </AppearanceProvider>)
  const checkSizes = () => {
    expect(getComputedStyle(screen.getByText('Supporting text')).fontSize).toBe('1rem')
    expect(getComputedStyle(screen.getByText('Helpful text')).fontSize).toBe('0.875rem')
    expect(getComputedStyle(screen.getByRole('button', { name: 'Small action' })).fontSize).toBe('0.875rem')
    expect(getComputedStyle(screen.getByText('Owner').parentElement!).fontSize).toBe('0.875rem')
    const label = screen.getByText('Organization name', { selector: 'label' })
    expect(getComputedStyle(label).transform).toContain('scale(0.875)')
    expect(getComputedStyle(label.parentElement!.querySelector('legend')!).fontSize).toBe('0.875em')
  }
  checkSizes()
  fireEvent.click(screen.getByRole('button', { name: 'Dark' }))
  checkSizes()
})

it('applies dark colors immediately and restores them on a new mount', () => {
  const { unmount } = render(<AppearanceProvider><Example /></AppearanceProvider>)
  const light = getComputedStyle(screen.getByTestId('surface')).backgroundColor
  fireEvent.click(screen.getByRole('button', { name: 'Dark' }))
  const dark = getComputedStyle(screen.getByTestId('surface')).backgroundColor
  expect(dark).not.toBe(light)
  expect(localStorage.getItem('identity.appearance')).toBe('dark')
  unmount()
  render(<AppearanceProvider><Example /></AppearanceProvider>)
  expect(screen.getByText('dark')).toBeTruthy()
  expect(getComputedStyle(screen.getByTestId('surface')).backgroundColor).toBe(dark)
})

it('reports when the browser cannot save the selected appearance', () => {
  render(<AppearanceProvider><Example /></AppearanceProvider>)
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('Storage unavailable') })
  fireEvent.click(screen.getByRole('button', { name: 'Dark' }))
  expect(screen.getByText('dark')).toBeTruthy()
  expect(screen.getByText(/could not save it/)).toBeTruthy()
})
