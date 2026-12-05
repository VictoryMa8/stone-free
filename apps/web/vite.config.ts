import ui from '@nuxt/ui/vite'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'

export default defineConfig({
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
})
