import { createContext, useContext } from 'react'

export type Appearance = 'light' | 'dark'
export type AppearanceContextValue = {
  appearance: Appearance
  setAppearance: (appearance: Appearance) => void
  error: string | null
}

export const AppearanceContext = createContext<AppearanceContextValue | null>(null)

export function useAppearance() {
  const context = useContext(AppearanceContext)
  if (!context) throw new Error('AppearanceProvider is required.')
  return context
}
