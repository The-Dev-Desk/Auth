import { getContrastRatio } from '@mui/material/styles'
import { expect, it } from 'vitest'
import { avatarColor } from './avatarColor'

it('chooses a stable, varied palette with accessible white initials', () => {
  const colors = new Set(Array.from({ length: 1000 }, (_, i) => avatarColor(`identity-${i}`)))
  expect(colors.size).toBeGreaterThan(1)
  for (const color of colors) expect(getContrastRatio(color, '#fff')).toBeGreaterThanOrEqual(4.5)
  expect(avatarColor('same-id')).toBe(avatarColor('same-id'))
  expect(getContrastRatio(avatarColor(undefined), '#fff')).toBeGreaterThanOrEqual(4.5)
})
