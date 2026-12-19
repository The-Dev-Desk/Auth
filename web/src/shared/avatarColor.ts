const avatarColors = [
  '#4F46E5',
  '#0F766E',
  '#1D4ED8',
  '#6D28D9',
  '#A21CAF',
  '#BE123C',
  '#92400E',
  '#0369A1',
  '#166534',
]

export function avatarColor(id: string | undefined): string {
  if (!id) return avatarColors[0]
  let hash = 2166136261
  for (let i = 0; i < id.length; i++) {
    hash = Math.imul(hash ^ id.charCodeAt(i), 16777619)
  }
  return avatarColors[(hash >>> 0) % avatarColors.length]
}
