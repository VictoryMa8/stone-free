<script setup lang="ts">
import { computed, ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UInputNumber from '@nuxt/ui/components/InputNumber.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import USelectMenu from '@nuxt/ui/components/SelectMenu.vue'
import BudgetSetup from '../budget/BudgetSetup.vue'
import ItemCard from '../components/ItemCard.vue'
import BudgetOverview from '../components/BudgetOverview.vue'
import BudgetSummary from '../components/BudgetSummary.vue'
import ConnectionStatus from '../components/ConnectionStatus.vue'
import WorkspaceSkeleton from '../components/WorkspaceSkeleton.vue'
import LedgerPanel from '../ledger/LedgerPanel.vue'
import { sampleLedger, sampleLedgerRows, loadSampleLedger, annotateSampleLedger } from './sampleLedger'
import SignInPage from '../signin/SignInPage.vue'
import { sampleCategories, sampleItems } from './sampleData'

const ledgerPanel = ref<InstanceType<typeof LedgerPanel>>()

function showCategory(category: string) {
  ledgerPanel.value?.selectCategory(category, { from: '2026-12-01', through: '2026-12-31' })
}

const planOverrides = ref<Record<string, number>>({})
const categories = computed(() => sampleCategories.map((category) => ({
  ...category,
  plannedCents: planOverrides.value[category.id] ?? category.plannedCents,
  spentCents: sampleLedgerRows.value.reduce((total, transaction) => (
    total + (transaction.date.startsWith('2026-12-') && !transaction.pending && transaction.categoryId === category.id
      ? transaction.amountCents : 0)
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
  <h1 class="sf-sr-only">Design Gallery</h1>
  <div class="gallery-grid">
    <BudgetOverview
      class="gallery-wide"
      title="December Budget"
      :categories="categories"
    >
      <template #actions>
        <UModal
          v-model:open="planVisible"
          title="Edit Sample Plan"
          description="Adjust the monthly target for one sample category."
          :ui="{ description: 'sr-only' }"
          @update:open="open => open && loadPlan()"
        >
          <UButton label="Edit Plan" icon="i-lucide-pencil" color="primary" class="sf-control budget-action" />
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
              <UFormField label="Monthly Plan" name="planAmount">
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
    </BudgetOverview>

    <BudgetSummary id="budget" :categories="categories" @select-category="showCategory" />
    <div id="transactions">
      <LedgerPanel ref="ledgerPanel" :initial-view="sampleLedger"
        :load="loadSampleLedger" :annotate="annotateSampleLedger" />
    </div>

    <section class="gallery-wide" aria-labelledby="connections-title">
      <UCard class="sf-panel sf-sticky-panel">
        <div class="sf-sticky-heading">
          <h2 id="connections-title" class="sf-section-title">
            Connection States <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-section-icon" />
          </h2>
        </div>
        <ul class="connections-list">
          <li><ConnectionStatus name="Sample Credit Union" state="synced" detail="Transactions are up to date." /></li>
          <li><ConnectionStatus name="Sample Bank" state="importing" detail="The bank is still preparing your transaction history." /></li>
          <li><ConnectionStatus name="Sample Card Issuer" state="syncing" detail="Checking for new transactions." /></li>
          <li><ConnectionStatus name="Sample Savings Bank" state="error" detail="The last sync failed (INSTITUTION_DOWN)." /></li>
          <li><ConnectionStatus name="Sample Card Issuer" state="reconnect" detail="The bank needs you to sign in again."
            last-synced="Last synced Dec 20, 2026, 7:02 AM" /></li>
        </ul>
      </UCard>
    </section>
  </div>

  <section class="bank-preview" aria-labelledby="items-title">
    <h2 id="items-title" class="sf-section-title">
      Accounts <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-section-icon" />
    </h2>
    <div class="item-previews">
      <UCard v-for="item in sampleItems" :key="item.id" class="sf-panel">
        <ItemCard :item="item" />
      </UCard>
    </div>
  </section>
  <div id="sign-in-preview" class="bank-preview">
    <SignInPage preview />
  </div>
  <details class="loading-previews">
    <summary>
      <span class="sf-section-title">
        Loading States <UIcon name="i-lucide-loader-circle" aria-hidden="true" class="sf-section-icon" />
      </span>
    </summary>
    <div class="loading-preview-panels">
      <WorkspaceSkeleton kind="ledger" />
      <WorkspaceSkeleton kind="accounts" />
    </div>
  </details>
  <details class="loading-previews">
    <summary><span class="sf-section-title">Budget Setup States</span></summary>
    <div class="loading-preview-panels">
      <BudgetSetup month="December 2026" :items="[]" />
      <BudgetSetup month="December 2026" :items="[sampleItems[2]]" />
      <BudgetSetup month="December 2026" :items="[sampleItems[1]]" />
    </div>
  </details>
  <p class="sf-sr-only" aria-live="polite">{{ planFeedback }}</p>
</template>

<style scoped>
.bank-preview { display: grid; gap: var(--sf-space-4); margin-top: var(--sf-space-5); }
.item-previews { display: grid; gap: var(--sf-space-4); }
.loading-previews { margin-top: var(--sf-space-5); }
.loading-previews summary { width: fit-content; color: var(--sf-primary); font-weight: 600; }
.loading-previews summary .sf-section-title { display: inline-flex; }
.loading-preview-panels { display: grid; gap: var(--sf-space-4); margin-top: var(--sf-space-3); }

.budget-action {
  background: var(--sf-budget-action);
  color: var(--sf-on-budget-action);
  box-shadow: inset 0 0 0 1px var(--sf-budget-track);
}
.budget-action:is(:hover, :active) { background: var(--sf-budget-action-hover); }
.budget-action:focus-visible { outline-color: var(--sf-budget-text); }

.gallery-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--sf-space-5);
  align-items: start;
}

.gallery-wide { grid-column: 1 / -1; }
.connections-list {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  column-gap: var(--sf-space-5);
  margin: var(--sf-space-4) 0 0;
  padding: 0;
  list-style: none;
}
.connections-list li { padding-block: var(--sf-space-3); }
.connections-list li:nth-child(n+4) { border-top: 1px solid var(--sf-line); }

.plan-form { display: grid; gap: var(--sf-space-4); }
.plan-actions { display: flex; justify-content: flex-end; gap: var(--sf-space-2); }

@media (min-width: 70rem) {
  .gallery-grid { grid-template-columns: 20rem minmax(0, 1fr); }
}

@media (max-width: 39rem) {
  .connections-list { display: block; }
  .connections-list li + li { border-top: 1px solid var(--sf-line); }
}

</style>
