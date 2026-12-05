# Stone Free design system

The standalone Vue frontend uses Nuxt UI 4 and Tailwind CSS through the Vite plugin, with routing integration disabled. The **Ultramarine and Vivid Seafoam** palette pairs EB Garamond display headings with Inter labels, controls, and tabular figures. Fontsource fonts and Lucide icons are bundled with the app. [Nuxt UI for standalone Vue](https://ui.nuxt.com/docs/getting-started/installation/vue)

## Run the gallery

Use Node.js 22.12 or later. The gallery was verified with Node.js 24.

```sh
cd apps/web
npm ci
npm run dev
```

Open the local URL Vite prints. The gallery is the frontend's `/` entry point. Use **Appearance** to try System, Light, and Dark. System is the default and follows changes to your device preference. A manual appearance choice is saved locally. The sample budget stays in memory and resets on reload.

Select a category in the December budget to see its posted transactions. Try **Edit plan** to change a sample target, and type in the ledger search or choose a category or review status to see the rows update. Use the account and calendar icons to select an account or set either end of a date range. Choose **Edit** on a row to try the category and review controls. The connection cards demonstrate queued, syncing, synced, retrying, overdue, and reconnect states with sample accounts.

Run `npm run build` for the production bundle and Vue TypeScript check. Vite generates Nuxt UI's theme types in `node_modules` before the check. To repeat just the check after Vite has run, use `npm run typecheck`. The gallery is the interactive reference for the app's components and theme.

## Tokens and components

| Role | Light | Dark |
| --- | --- | --- |
| Page | `#E9EDFF` | `#141A2E` |
| Raised surface | `#F9FAFF` | `#1F2944` |
| Text | `#242747` | `#F1F3FF` |
| Primary, ultramarine | `#3E4CC3` | `#A8B2FF` |
| Secondary, vivid seafoam | `#009E91` | `#35F2D8` |
| Groceries, ultramarine | `#3E4CC3` | `#A8B2FF` |
| Dining, poppy | `#B64349` | `#FF9288` |
| Bills, teal | `#23786C` | `#74DCC5` |
| Transit, ochre | `#8C5A12` | `#FFD079` |

- Edit color, typography, radius, and spacing roles in [tokens.css](../apps/web/src/theme/tokens.css). The [Nuxt UI stylesheet](../apps/web/src/theme/nuxt-ui.css) maps those roles to Tailwind theme variables and Nuxt UI's `--ui-*` variables. Shared component slot styles live in [vite.config.ts](../apps/web/vite.config.ts). The primary action and Groceries share ultramarine through separate roles. Reserve the category roles for category identity and use dedicated status roles with text and icons.
- Use the shared [USD formatter](../apps/web/src/components/formatMoney.ts) and `.sf-number` for tabular figures. The gallery fixture uses integer cents.
- Import standard controls, forms, dialogs, and tables explicitly from `@nuxt/ui/components/`. Reuse the existing domain compositions and handle actions at the page level. [BudgetSummary](../apps/web/src/components/BudgetSummary.vue) · [TransactionTable](../apps/web/src/components/TransactionTable.vue) · [ConnectionStatus](../apps/web/src/components/ConnectionStatus.vue)
- Add new recurring UI to the [gallery](../apps/web/src/gallery/Gallery.vue). Check both themes, keyboard focus and announcements, and narrow-screen layout. Keep chart values available as text and label status directly.
