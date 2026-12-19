const articles = new Set(['the', 'a', 'an'])
const legalSuffixes = new Set([
  'ag', 'bv', 'co', 'company', 'corp', 'corporation', 'gmbh', 'inc', 'incorporated',
  'llc', 'llp', 'lllp', 'lp', 'ltd', 'limited', 'pc', 'plc', 'pllc', 'pty', 'sa', 'sarl',
])

function uppercaseInitials(value: string) {
  return Array.from(value.toUpperCase()).slice(0, 2).join('')
}

export function userInitials(name?: string | null) {
  const words = name?.trim().split(/\s+/).filter(Boolean) ?? []
  if (!words.length) return ''
  const first = Array.from(words[0])[0]
  const last = words.length > 1 ? Array.from(words[words.length - 1])[0] : ''
  return uppercaseInitials(first + last)
}

export function organizationInitials(name?: string | null) {
  const original = name?.trim().split(/\s+/).filter(Boolean) ?? []
  const words = [...original]
  while (words.length && articles.has(words[0].toLowerCase())) words.shift()
  while (words.length && legalSuffixes.has(words[words.length - 1].replace(/[.,]/g, '').toLowerCase())) words.pop()
  const remaining = words.length ? words : original
  if (!remaining.length) return ''
  const first = Array.from(remaining[0])
  return uppercaseInitials(remaining.length === 1 ? first.slice(0, 2).join('') : first[0] + Array.from(remaining[1])[0])
}
