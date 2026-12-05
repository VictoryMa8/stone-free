<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from 'vue'
import UApp from '@nuxt/ui/components/App.vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UInputNumber from '@nuxt/ui/components/InputNumber.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import USelectMenu from '@nuxt/ui/components/SelectMenu.vue'
import BankConnection from '../components/BankConnection.vue'
import BudgetSummary from '../components/BudgetSummary.vue'
import ConnectionStatus from '../components/ConnectionStatus.vue'
import StoneFreeMark from '../components/StoneFreeMark.vue'
import LedgerPanel from '../ledger/LedgerPanel.vue'
import { sampleLedger, sampleLedgerRows, loadSampleLedger, annotateSampleLedger } from './sampleLedger'
import { themePreference } from '../theme/preference'
import type { ThemePreference } from '../theme/preference'
import { sampleCategories } from './sampleData'

const BankPage = defineAsyncComponent(() => import('../bank/BankPage.vue'))
const LedgerPage = defineAsyncComponent(() => import('../ledger/LedgerPage.vue'))
const isBankPage = window.location.pathname === '/bank'
const isLedgerPage = window.location.pathname === '/ledger'
const isGallery = !isBankPage && !isLedgerPage
const ledgerPanel = ref<InstanceType<typeof LedgerPanel>>()

const navItems = [
  { label: 'Design Gallery', href: '/', icon: 'i-lucide-swatch-book', active: isGallery },
  { label: 'Ledger', href: '/ledger', icon: 'i-lucide-book-open', active: isLedgerPage },
  { label: 'Connect a Bank', href: '/bank', icon: 'i-lucide-landmark', active: isBankPage },
] as const

const themes = [
  { label: 'System', value: 'system', icon: 'i-lucide-monitor' },
  { label: 'Light', value: 'light', icon: 'i-lucide-sun' },
  { label: 'Dark', value: 'dark', icon: 'i-lucide-moon' },
] satisfies { label: string; value: ThemePreference; icon: string }[]

function showCategory(category: string) {
  ledgerPanel.value?.selectCategory(category, { from: '2026-12-01', through: '2026-12-31' })
}

const planOverrides = ref<Record<string, number>>({})
const categories = computed(() => sampleCategories.map((category) => ({
  ...category,
  plannedCents: planOverrides.value[category.id] ?? category.plannedCents,
  spentCents: sampleLedgerRows.value.reduce((total, transaction) => (
    total + (transaction.date.startsWith('2026-12-') && transaction.categoryId === category.id ? transaction.amountCents : 0)
  ), 0),
})))

const planVisible = ref(false)
const editingCategory = ref(categories.value[0].id)
const plannedDollars = ref<number>()
const planFeedback = ref('')

function loadPlan() {
  const category = categories.value.find(({ id }) => id === editingCategory.value)
  plannedDollars.value = category ? category.plannedCents / 100 : undefined
}

function savePlan() {
  if (plannedDollars.value === undefined || !Number.isFinite(plannedDollars.value) || plannedDollars.value < 0) return

  planOverrides.value[editingCategory.value] = Math.round(plannedDollars.value * 100)
  planFeedback.value = `${categories.value.find(({ id }) => id === editingCategory.value)?.label} plan updated.`
  planVisible.value = false
}
</script>

<template>
  <UApp :toaster="{ duration: 3000, progress: false, position: 'bottom-right', ui: { viewport: 'bottom-20' } }">
    <a class="skip-link" href="#main-content">Skip to content</a>
    <header class="site-header">
      <div class="site-bar shell">
        <a class="wordmark" href="/">
          <StoneFreeMark class="wordmark-mark" />
          Stone Free
        </a>
        <div class="header-actions">
          <USelectMenu
            v-model="themePreference"
            aria-label="Appearance"
            title="Appearance"
            :items="themes"
            value-key="value"
            :search-input="false"
            :trailing="false"
            :content="{ align: 'end' }"
            class="sf-control size-[var(--sf-control-height)] justify-center p-0 text-(--sf-secondary-text) ring-(--sf-secondary)/45"
          >
            <template #default="{ item }">
              <UIcon :name="item?.icon || 'i-lucide-monitor'" aria-hidden="true" class="size-5" />
            </template>
          </USelectMenu>
          <div v-if="isBankPage || isLedgerPage" id="page-header-actions"></div>
        </div>
      </div>
    </header>

    <main id="main-content" class="shell gallery" tabindex="-1">
      <BankPage v-if="isBankPage" />
      <LedgerPage v-else-if="isLedgerPage" />
      <template v-else>
        <div class="gallery-intro">
          <h1 class="sf-page-title">
            Design Gallery <UIcon name="i-lucide-swatch-book" aria-hidden="true" class="sf-page-heading-icon" />
          </h1>
          <p>Explore a sample budget, transactions, and bank connection states.</p>
        </div>

        <div class="main-grid">
          <BudgetSummary
            id="budget"
            title="December Budget"
            :categories="categories"
            @select-category="showCategory"
          >
            <template #actions>
              <UModal
                v-model:open="planVisible"
                title="Edit Sample Plan"
                description="Adjust the monthly target for one sample category."
                :ui="{ description: 'sr-only' }"
                @update:open="open => open && loadPlan()"
              >
                <UButton label="Edit Plan" icon="i-lucide-pencil" color="secondary" variant="outline" class="sf-control shrink-0" />
                <template #body>
                  <form class="plan-form" @submit.prevent="savePlan">
                    <UFormField label="Category" name="planCategory">
                      <USelectMenu
                        v-model="editingCategory"
                        value-key="id"
                        :items="categories"
                        :search-input="false"
                        class="sf-control w-full"
                        @update:model-value="loadPlan"
                      />
                    </UFormField>
                    <UFormField label="Monthly plan" name="planAmount">
                      <UInputNumber
                        v-model.optional="plannedDollars"
                        locale="en-US"
                        :format-options="{ style: 'currency', currency: 'USD' }"
                        :min="0"
                        :step-snapping="false"
                        :increment="false"
                        :decrement="false"
                        disable-wheel-change
                        class="w-full"
                        :ui="{ base: 'sf-control sf-number' }"
                      />
                    </UFormField>
                    <div class="plan-actions">
                      <UButton label="Cancel" type="button" variant="ghost" class="sf-control" @click="planVisible = false" />
                      <UButton label="Save Plan" type="submit" class="sf-control" :disabled="plannedDollars === undefined" />
                    </div>
                  </form>
                </template>
              </UModal>
            </template>
          </BudgetSummary>

          <section aria-labelledby="connections-title">
            <UCard class="sf-panel">
              <h2 id="connections-title">Bank Connections</h2>
              <ul class="connections-list">
                <li><ConnectionStatus name="Everyday checking" state="synced" detail="Last synced Dec 29, 9:41 AM" /></li>
                <li><ConnectionStatus name="Household credit card" state="syncing" detail="Checking for new transactions" /></li>
                <li><ConnectionStatus name="Travel credit card" state="reconnect" detail="Bank authorization expired" /></li>
                <li><ConnectionStatus name="Joint checking" state="queued" detail="Waiting for the next sync" /></li>
                <li><ConnectionStatus name="Emergency savings" state="retrying" detail="The next attempt is scheduled for 10:15 AM" /></li>
                <li><ConnectionStatus name="Holiday savings" state="stale" detail="Waiting for a fresh update"
                  last-synced="Last Successful Sync Dec 28, 9:41 AM" /></li>
              </ul>
            </UCard>
          </section>
        </div>

        <div id="transactions">
          <LedgerPanel ref="ledgerPanel" :initial-view="sampleLedger"
            :load="loadSampleLedger" :annotate="annotateSampleLedger" />
        </div>
        <div class="bank-preview">
          <BankConnection name="Synthetic Bank" state="unlinked"
            detail="Connect a test account to import posted USD transactions." :accounts="[]">
            <template #action>
              <UButton label="Open Bank Connection" to="/bank" icon="i-lucide-landmark" color="secondary" class="sf-control" />
            </template>
          </BankConnection>
        </div>
        <p class="sf-sr-only" aria-live="polite">{{ planFeedback }}</p>
      </template>
    </main>

    <nav class="bottom-nav" aria-label="Stone Free">
      <div class="bottom-nav-inner shell">
        <a
          v-for="item in navItems"
          :key="item.href"
          :href="item.href"
          :aria-current="item.active ? 'page' : undefined"
          class="bottom-nav-link"
          :class="{ 'is-active': item.active }"
        >
          <UIcon :name="item.icon" aria-hidden="true" class="size-4 shrink-0 bottom-nav-icon" />
          <span>{{ item.label }}</span>
        </a>
      </div>
    </nav>
  </UApp>
</template>

<style scoped>
.shell {
  width: min(100%, var(--sf-content-width));
  margin-inline: auto;
  padding-inline: var(--sf-gutter);
}

.skip-link {
  position: absolute;
  inset: var(--sf-space-2) auto auto var(--sf-space-2);
  z-index: 1;
  transform: translateY(-150%);
  padding: var(--sf-space-2) var(--sf-space-3);
  background: var(--sf-surface);
}

.skip-link:focus { transform: translateY(0); }
.site-header { border-bottom: 2px solid color-mix(in srgb, var(--sf-secondary) 35%, var(--sf-line)); }

.site-bar {
  display: flex;
  align-items: center;
  gap: var(--sf-space-8);
  min-height: 4.5rem;
  padding-block: var(--sf-space-2);
}

.wordmark {
  display: inline-flex;
  align-items: center;
  gap: var(--sf-space-2);
  flex-shrink: 0;
  color: var(--sf-text);
  font: 650 1.7rem/1 var(--sf-font-display);
  text-decoration: none;
}

.wordmark-mark {
  width: 2.25rem;
  height: 2.25rem;
  flex-shrink: 0;
}

.header-actions {
  display: flex;
  align-items: center;
  gap: var(--sf-space-2);
  margin-left: auto;
  font-size: var(--sf-text-sm);
}

#page-header-actions:empty { display: none; }

.bank-preview { margin-top: var(--sf-space-5); }

.gallery { padding-bottom: calc(var(--sf-space-16) + 5rem); }
.gallery-intro { padding-block: var(--sf-space-10) var(--sf-space-8); text-align: center; }
.gallery-intro h1 { letter-spacing: -0.035em; }
.gallery-intro p { margin-top: var(--sf-space-3); color: var(--sf-muted); }

.bottom-nav {
  position: fixed;
  inset-block-end: 0;
  inset-inline: 0;
  z-index: 30;
  border-top: 2px solid color-mix(in srgb, var(--sf-secondary) 35%, var(--sf-line));
  background: color-mix(in srgb, var(--sf-surface) 92%, transparent);
  backdrop-filter: blur(12px);
  padding-bottom: env(safe-area-inset-bottom);
}

.bottom-nav-inner {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--sf-space-2);
  max-width: 38rem;
  padding-block: var(--sf-space-2);
}

.bottom-nav-link {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: var(--sf-space-2);
  min-height: var(--sf-control-height);
  padding-inline: var(--sf-space-3);
  border-radius: var(--sf-radius-pill);
  color: var(--sf-muted);
  font-size: var(--sf-text-sm);
  font-weight: 550;
  text-decoration: none;
  white-space: nowrap;
  transition: background-color 140ms ease, color 140ms ease;
}

.bottom-nav-icon { color: var(--sf-secondary); }

.bottom-nav-link:hover {
  background: var(--sf-hover);
  color: var(--sf-secondary-text);
}

.bottom-nav-link.is-active {
  background: var(--sf-secondary-soft);
  color: var(--sf-secondary-text);
  font-weight: 650;
  box-shadow: inset 0 0 0 1px var(--sf-secondary);
}

.main-grid {
  display: grid;
  grid-template-columns: minmax(0, 2.15fr) minmax(0, 1fr);
  gap: var(--sf-space-5);
  margin-bottom: var(--sf-space-5);
}

.main-grid .sf-panel { height: 100%; }
.connections-list { margin: var(--sf-space-4) 0 0; padding: 0; list-style: none; }
.connections-list li { padding-block: var(--sf-space-3); }
.connections-list li + li { border-top: 1px solid var(--sf-line); }
.connections-list li:last-child { padding-bottom: 0; }

.plan-form { display: grid; gap: var(--sf-space-4); }
.plan-actions { display: flex; justify-content: flex-end; gap: var(--sf-space-2); }

@media (max-width: 53rem) {
  .main-grid { grid-template-columns: 1fr; }
  .connections-list { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); }
  .connections-list li { padding: var(--sf-space-2); }
  .connections-list li + li { border: 0; }
}

@media (max-width: 39rem) {
  .site-bar { gap: var(--sf-space-3); }
  .bottom-nav-inner {
    gap: var(--sf-space-1);
    padding-inline: var(--sf-space-2);
    padding-block: var(--sf-space-1);
  }
  .bottom-nav-link {
    flex-direction: column;
    gap: 0.2rem;
    padding: var(--sf-space-1) var(--sf-space-2);
    border-radius: var(--sf-radius-md);
    font-size: var(--sf-text-xs);
    line-height: 1.2;
  }
  .gallery-intro { padding-block: var(--sf-space-6) var(--sf-space-5); }
  .connections-list { display: block; }
  .connections-list li { padding: var(--sf-space-3) 0; }
  .connections-list li + li { border: 0; border-top: 1px solid var(--sf-line); }
}

</style>
