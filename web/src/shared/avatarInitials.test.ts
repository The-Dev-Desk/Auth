import { expect, it } from 'vitest'
import { organizationInitials, userInitials } from './avatarInitials'

it.each([
  ['John', 'J'],
  ['Steve Raman', 'SR'],
  ['  Stephen   S Raman  ', 'SR'],
  ['John Michael Smith', 'JS'],
  ['member@example.test', 'M'],
  ['', ''],
  ['   ', ''],
])('uses the first and last names for user initials: %s', (name, expected) => {
  expect(userInitials(name)).toBe(expected)
})

it.each([
  ['The Dev Desk LLC', 'DD'],
  ['Microsoft Corporation', 'MI'],
  ['Google', 'GO'],
  ['Acme Technologies', 'AT'],
  ['International Business Machines', 'IB'],
  ['3M', '3M'],
  [' an Example Co., Ltd. ', 'EX'],
  ['The', 'TH'],
  ['LLC', 'LL'],
  ['The LLC', 'TL'],
  ['', ''],
])('ignores organization articles and legal suffixes: %s', (name, expected) => {
  expect(organizationInitials(name)).toBe(expected)
})

it('limits expanded uppercase initials to two characters', () => {
  expect(Array.from(userInitials('ßmith Jones'))).toHaveLength(2)
  expect(Array.from(organizationInitials('ßeta'))).toHaveLength(2)
})
