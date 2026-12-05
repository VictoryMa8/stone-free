# Stone Free repository guidance

For frontend work, read the [design system guide](docs/design-system.md) and use the Vue gallery in `apps/web/src/gallery/Gallery.vue` as the working reference.

- Import Nuxt UI components explicitly from `@nuxt/ui/components/` for standard controls, dialogs, tables, and panels. The Tailwind integration runs through `apps/web/vite.config.ts` in standalone Vue with `router: false`. Reuse the budget, transaction, and connection compositions in `apps/web/src/components/`.
- Use semantic color, typography, and spacing roles from `apps/web/src/theme/tokens.css`. Map them to Nuxt UI and Tailwind in `apps/web/src/theme/nuxt-ui.css`. Keep USD display formatting in `apps/web/src/components/formatMoney.ts` and use tabular figures. Keep category colors and status meanings independent.
- Add reusable UI and meaningful states to the existing gallery with synthetic data. Verify both themes, keyboard focus and labels, and mobile reflow. Run `npm ci` and `npm run build` from `apps/web`.

If the private roadmap is available in your checkout at `docs/implementation-plan.md`, use it for scope and milestone order.
