import ui from '@nuxt/ui/vite'
import vue from '@vitejs/plugin-vue'
import { defineConfig, loadEnv } from 'vite'

function localApiTarget(mode: string) {
  const env = loadEnv(mode, '.', ['STONE_FREE_API_PORT'])
  const port = Number(env.STONE_FREE_API_PORT ?? 5080)
  if (!Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error('STONE_FREE_API_PORT must be a TCP port number.')
  }
  return `http://127.0.0.1:${port}`
}

export default defineConfig(({ mode }) => ({
  server: {
    host: 'localhost',
    port: 5173,
    strictPort: true,
    proxy: {
      '^/api(?:/|$)': {
        target: localApiTarget(mode),
        // Keep the browser's Host (localhost:5173). The API checks it against Server__PublicOrigin.
        changeOrigin: false,
      },
    },
  },
  preview: { proxy: {} },
  plugins: [
    vue(),
    ui({
      router: false,
      colorMode: false,
      autoImport: false,
      components: false,
      icon: { clientBundle: { scan: true } },
      ui: {
        button: {
          compoundVariants: [
            { color: 'primary', variant: 'solid', class: 'hover:bg-(--sf-primary-hover) active:bg-(--sf-primary-active)' },
            { color: 'secondary', variant: 'solid', class: 'text-(--sf-on-secondary) hover:bg-(--sf-secondary-hover) active:bg-(--sf-secondary-active)' },
            { color: 'secondary', variant: 'outline', class: 'text-(--sf-secondary-text) ring-(--sf-secondary)/55 hover:bg-(--sf-secondary-soft)/60' },
            { color: 'secondary', variant: 'soft', class: 'bg-(--sf-secondary-soft) text-(--sf-secondary-text) hover:bg-(--sf-secondary-soft)' },
            { color: 'secondary', variant: 'ghost', class: 'text-(--sf-secondary-text) hover:bg-(--sf-secondary-soft)/60' },
          ],
        },
        card: {
          slots: {
            root: 'rounded-[var(--sf-radius-lg)] shadow-[var(--sf-shadow)]',
            body: 'p-[var(--sf-panel-padding)] sm:p-[var(--sf-panel-padding)]',
          },
          variants: { variant: { outline: { root: 'bg-elevated ring-0' } } },
        },
        modal: {
          slots: {
            overlay: 'bg-(--sf-mask)',
            content: 'bg-elevated sm:max-w-[26rem]',
          },
        },
        input: { variants: { variant: { outline: { base: 'bg-elevated' } } } },
        inputNumber: { variants: { variant: { outline: { base: 'bg-elevated' } } } },
        selectMenu: {
          slots: { content: 'bg-elevated', item: 'data-highlighted:bg-muted' },
          variants: { variant: { outline: { base: 'bg-elevated' } } },
        },
      },
    }),
  ],
}))
