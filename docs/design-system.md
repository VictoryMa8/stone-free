# Stone Free Design System

The standalone Vue frontend uses Nuxt UI 4 and Tailwind CSS through the Vite plugin. Vue Router switches pages under the shared bottom navigation, with Nuxt UI's router integration disabled. Bricolage Grotesque sets display headings, and Inter sets labels, controls, and tabular figures. Use Title Case for interface headings and control labels. The budget card uses an indigo-to-violet gradient with an orange-to-gold progress bar. Fontsource fonts and Lucide icons are bundled with the app. [Nuxt UI for standalone Vue](https://ui.nuxt.com/docs/getting-started/installation/vue)

## Run the gallery

Use Node.js 22.12 or later.

```sh
cd apps/web
npm ci
npm run dev
```

Open `/design` on the local URL Vite prints. It needs no API. The bottom bar links to **Budget**, **Transactions**, **Accounts**, and **Settings**. Change **Appearance** in Settings, then reopen `/design` to review the gallery in the selected theme. System is the default and follows changes to your device preference. A manual Light or Dark choice is saved locally. The sample data stays in memory and resets on reload. To use live data, run the API as described in the [README](../README.md#run-it-locally).

Select a category in **December Budget** to see its transactions. Try **Edit Plan** to change a sample target, and search transactions or choose a category or review status to see the rows update. Use the account and calendar icons to select an account or set either end of a date range. Choose **Edit** on a row to try the category, exclude-from-budget, and review controls. Pending transactions carry a label, and money coming in shows a plus sign. **Connection States** and **Accounts** show synced, importing, syncing, failed, and reconnect states with sample banks. Open **Budget Setup States** to preview no banks, an import in progress, and a bank that needs reconnecting.

Run `npm run build` for the production bundle and Vue TypeScript check. Vite generates Nuxt UI's theme types in `node_modules` before the check. To repeat just the check after Vite has run, use `npm run typecheck`. The gallery is the interactive reference for the app's components and theme.

## Tokens and components

| Role | Light | Dark |
| --- | --- | --- |
| Page | `#F6F5FF` | `#151238` |
| Raised surface | `#FDFCFF` | `#211C50` |
| Text | `#16115E` | `#F8F6FF` |
| Primary | `#3730AA` | `#FFC85C` |
| Secondary | `#16115E` | `#BDB7FF` |
| Category ultramarine | `#3E4CC3` | `#A8B2FF` |
| Category poppy | `#B64349` | `#FF9288` |
| Category teal | `#23786C` | `#74DCC5` |
| Category ochre | `#8C5A12` | `#FFD079` |
| Category plum | `#7A3F9E` | `#D9B0FF` |
| Category moss | `#4C6A1F` | `#BFE08A` |
| Category slate | `#4A5A70` | `#B8C4D6` |
| Category rose | `#A63A6E` | `#FFA3CF` |

The four brand colors are indigo `#16115E`, violet `#3730AA`, orange `#FF653F`, and gold `#FFC85C`. Use orange and gold accents for navigation, icon backgrounds, applied filters, and actions on the budget card. The tint and text tokens keep those accents readable in both themes. [Color Hunt palette](https://colorhunt.co/palette/16115e3730aaff653fffc85c)

- Edit color, typography, radius, and spacing roles in [tokens.css](../apps/web/src/theme/tokens.css). The [Nuxt UI stylesheet](../apps/web/src/theme/nuxt-ui.css) maps those roles to Tailwind theme variables and Nuxt UI's `--ui-*` variables. Shared component slot styles live in [vite.config.ts](../apps/web/vite.config.ts). Reserve the category roles for category identity and use dedicated status roles with text and icons. Categories store a color name (`ultramarine` … `rose`) that maps to `--sf-category-<name>`.
- Use the shared [USD formatter](../apps/web/src/components/formatMoney.ts) and `.sf-number` for tabular figures. Amounts are integer cents. Transaction amounts follow Plaid's sign (positive is money out); `formatTransactionAmount` prefixes money in with a plus sign.
- Import standard controls, forms, dialogs, and tables explicitly from `@nuxt/ui/components/`. Reuse the existing domain compositions and handle actions at the page level. [BudgetSummary](../apps/web/src/components/BudgetSummary.vue) · [TransactionTable](../apps/web/src/components/TransactionTable.vue) · [ItemCard](../apps/web/src/components/ItemCard.vue) · [ConnectionStatus](../apps/web/src/components/ConnectionStatus.vue)
- Add new recurring UI to the [gallery](../apps/web/src/gallery/Gallery.vue). Check both themes, keyboard focus and announcements, and narrow-screen layout. Keep chart values available as text and label status directly.
