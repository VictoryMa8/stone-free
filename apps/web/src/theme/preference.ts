import { ref, watch } from 'vue'

export type ThemePreference = 'system' | 'light' | 'dark'

const storageKey = 'stone-free.theme'
const systemTheme = window.matchMedia('(prefers-color-scheme: dark)')

function readPreference(): ThemePreference {
  try {
    const stored = window.localStorage.getItem(storageKey)
    return stored === 'dark' || stored === 'light' ? stored : 'system'
  } catch {
    return 'system'
  }
}

export const themePreference = ref<ThemePreference>(readPreference())

function applyTheme() {
  const preference = themePreference.value
  const theme = preference === 'system'
    ? (systemTheme.matches ? 'dark' : 'light')
    : preference
  document.documentElement.dataset.theme = theme
  document.documentElement.classList.toggle('dark', theme === 'dark')
}

applyTheme()
systemTheme.addEventListener('change', applyTheme)

watch(themePreference, (preference) => {
  applyTheme()

  try {
    if (preference === 'system') {
      window.localStorage.removeItem(storageKey)
    } else {
      window.localStorage.setItem(storageKey, preference)
    }
  } catch {
    // The current choice still applies if storage is unavailable.
  }
}, { flush: 'sync' })
