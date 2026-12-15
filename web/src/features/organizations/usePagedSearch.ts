import { useEffect, useState } from 'react'

export function usePagedSearch() {
  const [input, setInput] = useState('')
  const [page, setPage] = useState<{ search: string; cursors: (string | null)[] }>({ search: '', cursors: [null] })

  useEffect(() => {
    const search = input.trim()
    if (search === page.search) return
    const timer = setTimeout(() => setPage({ search, cursors: [null] }), 400)
    return () => clearTimeout(timer)
  }, [input, page.search])

  return {
    input,
    setInput,
    search: page.search,
    cursor: page.cursors[page.cursors.length - 1],
    hasPrevious: page.cursors.length > 1,
    isDebouncing: input.trim() !== page.search,
    next: (cursor: string) => setPage((previous) => ({ ...previous, cursors: [...previous.cursors, cursor] })),
    previous: () => setPage((previous) => ({ ...previous, cursors: previous.cursors.slice(0, -1) })),
    resetPage: () => setPage((previous) => ({ ...previous, cursors: [null] })),
    reset: () => { setInput(''); setPage({ search: '', cursors: [null] }) },
  }
}
