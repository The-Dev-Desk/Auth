function pendingStorageKey(scope: string, fingerprint: string) {
  return `identity.pending.${encodeURIComponent(scope)}.${encodeURIComponent(fingerprint)}`
}

export function hasPendingRequest(scope: string, fingerprint: string) {
  return sessionStorage.getItem(pendingStorageKey(scope, fingerprint)) !== null
}

// Keep the same key and payload across retries, including a page reload.
export function pendingRequest<T>(scope: string, fingerprint: string, makeBody: () => T) {
  const storageKey = pendingStorageKey(scope, fingerprint)
  const stored = sessionStorage.getItem(storageKey)
  if (stored) {
    const pending = JSON.parse(stored) as { key: string; body: T; createdAt: number }
    if (!pending.createdAt || Date.now() - pending.createdAt >= 23 * 60 * 60 * 1000) {
      throw new Error('This request is too old to retry safely. Check whether it succeeded before starting a new request.')
    }
    return { ...pending, storageKey }
  }
  const pending = { key: crypto.randomUUID(), body: makeBody(), createdAt: Date.now() }
  sessionStorage.setItem(storageKey, JSON.stringify(pending))
  return { ...pending, storageKey }
}
