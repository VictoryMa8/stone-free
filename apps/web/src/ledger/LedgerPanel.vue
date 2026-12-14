<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UCheckbox from '@nuxt/ui/components/Checkbox.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UInput from '@nuxt/ui/components/Input.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import USelect from '@nuxt/ui/components/Select.vue'
import { useToast } from '@nuxt/ui/composables/useToast'
import TransactionTable from '../components/TransactionTable.vue'
import PostedDatePicker from './PostedDatePicker.vue'
import { accountIcon, accountLabel } from '../accounts/accounts'
import { categoryIcon, emptyFilters, postedDateLabel } from './ledger'
import type { LedgerEdit, LedgerFilter, LedgerRow, LedgerView, PostedDates } from './ledger'

const props = defineProps<{
  initialView: LedgerView
  load: (filter: LedgerFilter, signal?: AbortSignal) => Promise<LedgerView>
  annotate: (edit: LedgerEdit) => Promise<void>
  pageHeading?: boolean
}>()

const view = ref(props.initialView)
const filters = ref(emptyFilters())
const accountSelect = ref<{ triggerRef?: HTMLElement }>()
const hasAppliedFilters = ref(false)
const loading = ref(false)
const saving = ref(false)
const error = ref('')
const editError = ref('')
const reviewError = ref('')
const savingReview = ref<string>()
const toast = useToast()
const heading = ref<HTMLElement>()
const editing = ref<LedgerRow>()
const editorOpen = ref(false)
const categoryId = ref('automatic')
const excluded = ref(false)
const reviewed = ref(false)
let trigger: HTMLElement | undefined
let pendingSearch: number | undefined
let request: AbortController | undefined
let panelActive = true

const uncategorized = { label: 'Uncategorized', value: 'uncategorized', icon: categoryIcon(undefined) }
const categoryItems = computed(() => view.value.categories.map(({ id, name, icon }) => ({
  label: name, value: id, icon: categoryIcon(icon),
})))
const categoriesById = computed(() => new Map(view.value.categories.map(category => [category.id, category])))
const accountsById = computed(() => new Map(view.value.accounts.map(account => [account.id, account])))
const categoryFilters = computed(() => [
  { label: 'All', value: 'all', icon: 'i-lucide-tags' },
  uncategorized,
  ...categoryItems.value,
])
const editCategories = computed(() => [
  { label: automaticLabel.value, value: 'automatic', icon: 'i-lucide-sparkles' },
  ...categoryItems.value,
])
/** Shows what "automatic" resolves to for the row being edited, when Stone Free can tell. */
const automaticLabel = computed(() => {
  const row = editing.value
  if (!row || row.categoryChosen) return 'Automatic'
  const name = row.categoryId ? categoriesById.value.get(row.categoryId)?.name : undefined
  return name ? `Automatic (${name})` : 'Automatic (Uncategorized)'
})
const accountFilters = computed(() => [
  { value: 'all', label: 'All Accounts', icon: 'i-lucide-landmark' },
  ...view.value.accounts.map(({ id, name, mask, type, institution }) => ({
    value: id, label: `${institution} · ${accountLabel(name, mask)}`, icon: accountIcon(type),
  })),
])
const reviewFilters = [
  { label: 'All', value: 'all', icon: 'i-lucide-list-checks' },
  { label: 'Needs Review', value: 'needs-review', icon: 'i-lucide-clock-3' },
  { label: 'Reviewed', value: 'reviewed', icon: 'i-lucide-circle-check' },
]
const choiceGroups = computed(() => [
  { key: 'category', label: 'Category', items: categoryFilters.value },
  { key: 'review', label: 'Review Status', items: reviewFilters },
] as const)
const accountAndDateFilters = computed(() => {
  const { account, from, through } = filters.value
  return [
    account !== 'all' && accountFilters.value.find(item => item.value === account)?.label,
    postedDateLabel(from, through),
  ].filter((label): label is string => typeof label === 'string' && label.length > 0)
})
const hasFilters = computed(() => {
  const { search, category, review } = filters.value
  return Boolean(search || category !== 'all' || review !== 'all' || accountAndDateFilters.value.length)
})
const rows = computed(() => view.value.rows.map((row) => {
  const category = row.categoryId ? categoriesById.value.get(row.categoryId) : undefined
  const account = accountsById.value.get(row.accountId)
  return {
    ...row,
    categoryId: row.categoryId ?? '',
    categoryLabel: category?.name ?? 'Uncategorized',
    categoryIcon: categoryIcon(category?.icon),
    categoryColor: category ? `var(--sf-category-${category.color})` : undefined,
    accountLabel: account ? accountLabel(account.name, account.mask) : '',
  }
}))

const monthFormatter = new Intl.DateTimeFormat('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' })
const monthGroups = computed(() => {
  const months = new Map<string, typeof rows.value>()
  for (const row of rows.value) {
    const key = row.date.slice(0, 7)
    const group = months.get(key)
    if (group) group.push(row)
    else months.set(key, [row])
  }
  if (months.size === 0) return [{ key: 'empty', label: '', rows: [] }]
  return Array.from(months, ([key, group]) => ({
    key,
    label: monthFormatter.format(new Date(group[0].date)),
    rows: group,
  }))
})

function setPostedDates(dates: PostedDates) {
  filters.value = { ...filters.value, ...dates }
}

function cancelRefresh() {
  window.clearTimeout(pendingSearch)
  request?.abort()
}

async function refresh() {
  cancelRefresh()

  const current = new AbortController()
  request = current
  const { search, account, category, review, from, through } = filters.value
  const query = {
    search: search.trim(),
    account: account === 'all' ? '' : account,
    category: category === 'all' ? '' : category,
    review: review === 'all' ? '' : review,
    from,
    through,
  }

  loading.value = true
  error.value = ''
  try {
    const result = await props.load(query, current.signal)
    if (current.signal.aborted) return
    view.value = result
    hasAppliedFilters.value = Object.values(query).some(Boolean)
  } catch (cause) {
    if (!current.signal.aborted)
      error.value = cause instanceof Error ? cause.message : 'Transactions could not load.'
  } finally {
    if (!current.signal.aborted) loading.value = false
  }
}

watch(() => ({ ...filters.value }), (next, previous) => {
  cancelRefresh()
  error.value = ''
  if (next.search.trim() !== previous.search.trim()) {
    loading.value = true
    pendingSearch = window.setTimeout(refresh, 250)
  } else {
    void refresh()
  }
})
onBeforeUnmount(() => {
  panelActive = false
  cancelRefresh()
  toast.clear()
})

function clear() {
  filters.value = emptyFilters()
  accountSelect.value?.triggerRef?.focus()
}

defineExpose({
  refresh,
  selectCategory(category: string, dates: PostedDates) {
    filters.value = { ...emptyFilters(), category, ...dates }
    heading.value?.focus()
  },
})

function openEditor(row: LedgerRow, event: MouseEvent) {
  trigger = event.currentTarget as HTMLElement
  editing.value = row
  categoryId.value = row.categoryChosen && row.categoryId ? row.categoryId : 'automatic'
  excluded.value = row.excluded
  reviewed.value = row.reviewed
  editError.value = ''
  editorOpen.value = true
}

function restoreFocus() {
  if (trigger?.isConnected) trigger.focus()
  else heading.value?.focus()
}

async function toggleReviewed(row: LedgerRow, event: MouseEvent) {
  if (savingReview.value || loading.value) return
  const button = event.currentTarget as HTMLElement
  const hadFocus = document.activeElement === button
  const edit = { ...ownerChoices(row), reviewed: !row.reviewed }
  savingReview.value = row.id
  reviewError.value = ''
  try {
    await props.annotate(edit)
    if (!panelActive) return
    updateRow(edit)
    toast.add({
      title: edit.reviewed ? `${row.description} marked as reviewed.` : `${row.description} marked as needing review.`,
      icon: 'i-lucide-circle-check',
      color: 'success',
    })
    await refresh()
    if (hadFocus && !button.isConnected && document.activeElement === document.body) heading.value?.focus()
  } catch (cause) {
    reviewError.value = cause instanceof Error ? cause.message : 'Review status could not be saved.'
  } finally {
    savingReview.value = undefined
  }
}

function ownerChoices(row: LedgerRow): LedgerEdit {
  return { id: row.id, categoryId: row.categoryChosen ? row.categoryId : null, excluded: row.excluded, reviewed: row.reviewed }
}

function updateRow(edit: LedgerEdit) {
  view.value = {
    ...view.value,
    rows: view.value.rows.map(row => row.id === edit.id
      ? { ...row, excluded: edit.excluded, reviewed: edit.reviewed, categoryChosen: edit.categoryId !== null,
          categoryId: edit.categoryId ?? (row.categoryChosen ? null : row.categoryId) }
      : row),
  }
}

async function save() {
  if (!editing.value || saving.value) return
  saving.value = true
  editError.value = ''
  try {
    const edit = {
      id: editing.value.id,
      categoryId: categoryId.value === 'automatic' ? null : categoryId.value,
      excluded: excluded.value,
      reviewed: reviewed.value,
    }
    await props.annotate(edit)
    if (!panelActive) return
    updateRow(edit)
    await refresh()
    editorOpen.value = false
    await nextTick()
    if (panelActive) {
      toast.add({
        title: `Changes saved for ${editing.value.description}.`,
        icon: 'i-lucide-circle-check',
        color: 'success',
      })
    }
  } catch (cause) {
    editError.value = cause instanceof Error ? cause.message : 'Changes could not be saved.'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UCard class="sf-panel sf-sticky-panel">
    <section class="ledger-stack ledger-content" aria-label="Transactions">
      <div class="ledger-section-heading sf-sticky-heading">
        <component :is="pageHeading ? 'h1' : 'h2'" ref="heading" tabindex="-1"
          class="sf-section-title sf-section-title-compact">
          Transactions <UIcon name="i-lucide-receipt-text" aria-hidden="true" class="sf-section-icon" />
        </component>
        <p class="sf-number ledger-count" role="status">
          {{ loading ? 'Updating…' : `${rows.length}${view.truncated ? '+' : ''} Transactions · USD` }}
        </p>
      </div>
      <div class="ledger-toolbar">
        <UInput v-model="filters.search" aria-label="Search" type="search" maxlength="200"
          placeholder="Search" icon="i-lucide-search" class="min-w-0 w-full"
          :ui="{ base: 'sf-control', leadingIcon: 'text-(--sf-accent-gold-text)' }" />
        <USelect ref="accountSelect" v-model="filters.account" :items="accountFilters"
          aria-label="Account" title="Account" :trailing="false"
          :color="filters.account === 'all' ? 'neutral' : 'secondary'"
          :variant="filters.account === 'all' ? 'outline' : 'soft'"
          :content="{ align: 'end', position: 'popper' }"
          class="sf-control size-[var(--sf-control-height)] justify-center p-0">
          <template #default="{ item }">
            <UIcon :name="item?.icon || 'i-lucide-landmark'" aria-hidden="true" class="size-5" />
          </template>
        </USelect>
        <PostedDatePicker :from="filters.from" :through="filters.through" @select="setPostedDates" />
      </div>
      <div class="ledger-choices">
        <div v-for="group in choiceGroups" :key="group.key" role="group" :aria-label="group.label"
          class="filter-choice-options">
          <UButton v-for="item in group.items" :key="item.value"
            :label="item.label" :icon="item.icon" size="sm"
            :variant="filters[group.key] === item.value ? 'soft' : 'outline'"
            :color="filters[group.key] === item.value ? 'secondary' : 'neutral'"
            :aria-pressed="filters[group.key] === item.value"
            class="filter-choice" @click="filters[group.key] = item.value" />
        </div>
      </div>
      <div v-if="error" class="ledger-actions items-center">
        <p class="ledger-error" role="alert">{{ error }}</p>
        <UButton label="Retry Filters" size="sm" color="secondary" variant="ghost" class="sf-control" @click="refresh" />
      </div>
      <div v-if="hasFilters" class="ledger-filter-summary">
        <ul v-if="accountAndDateFilters.length" aria-label="Active filters" class="filter-list">
          <li v-for="label in accountAndDateFilters" :key="label">{{ label }}</li>
        </ul>
        <UButton label="Clear Filters" size="sm" color="secondary" variant="ghost" class="sf-control ml-auto" @click="clear" />
      </div>
      <p v-if="reviewError" role="alert" class="ledger-error">{{ reviewError }}</p>
      <div class="ledger-months" :aria-busy="loading">
        <div v-for="month in monthGroups" :key="month.key" class="ledger-month">
          <h3 v-if="month.label">{{ month.label }}</h3>
          <TransactionTable :rows="month.rows" :caption="month.label ? `Transactions for ${month.label}` : 'Transactions'"
            date-prominent flush>
            <template #category="{ row }">
              <span class="ledger-category" :style="{ '--category-icon-color': row.categoryColor }">
                <UIcon :name="row.categoryIcon" aria-hidden="true" data-category-icon class="size-4 shrink-0" />
                {{ row.categoryLabel }}
              </span>
            </template>
            <template #details="{ row }">
              <span class="ledger-detail">
                {{ row.accountLabel }}
                <span v-if="row.pending || row.excluded" class="ledger-flags">
                  <span v-if="row.pending" class="ledger-flag">Pending</span>
                  <span v-if="row.excluded" class="ledger-flag">Excluded from Budget</span>
                </span>
                <UButton :label="row.reviewed ? 'Reviewed' : 'Needs Review'"
                  :aria-label="`Reviewed: ${row.description}`"
                  :aria-pressed="row.reviewed" :aria-busy="savingReview === row.id"
                  :aria-disabled="loading || Boolean(savingReview)"
                  :icon="row.reviewed ? 'i-lucide-circle-check' : 'i-lucide-clock-3'"
                  color="neutral" variant="ghost" size="xs" :ui="{ label: 'whitespace-normal text-left' }"
                  class="review-toggle sf-control" :class="row.reviewed ? 'reviewed' : 'needs-review'"
                  @click="toggleReviewed(row, $event)" />
              </span>
            </template>
            <template #actions="{ row }">
              <UButton label="Edit" icon="i-lucide-pencil" :aria-label="`Edit ${row.description}`"
                color="secondary" variant="ghost" class="ledger-edit sf-control"
                :ui="{ leadingIcon: 'hidden sm:block' }"
                :disabled="loading || Boolean(savingReview)" @click="openEditor(row, $event)" />
            </template>
            <template #empty>
              <p v-if="loading">Updating transactions…</p>
              <p v-else-if="hasAppliedFilters">No transactions match these filters.</p>
              <p v-else>No transactions yet. <RouterLink to="/accounts" class="underline underline-offset-2">Connect a Bank</RouterLink></p>
            </template>
          </TransactionTable>
        </div>
      </div>
    </section>

    <UModal v-model:open="editorOpen" title="Edit Transaction"
      :description="editing?.description" :dismissible="!saving" :close="!saving"
      @after:leave="restoreFocus">
      <template #body>
        <form class="ledger-stack" @submit.prevent="save">
          <UFormField label="Category" name="editCategory">
            <USelect v-model="categoryId" :items="editCategories" class="sf-control w-full" :disabled="saving" />
          </UFormField>
          <UCheckbox v-model="excluded" label="Exclude from Budget" :disabled="saving" />
          <UCheckbox v-model="reviewed" label="Reviewed" :disabled="saving" />
          <p v-if="editError" class="ledger-error" role="alert">{{ editError }}</p>
          <div class="ledger-actions justify-end">
            <UButton label="Cancel" type="button" variant="ghost" class="sf-control"
              :disabled="saving" @click="editorOpen = false" />
            <UButton label="Save Changes" type="submit" class="sf-control" :loading="saving" />
          </div>
        </form>
      </template>
    </UModal>
  </UCard>
</template>

<style scoped>
.ledger-stack { display: grid; gap: var(--sf-space-4); min-width: 0; }
.ledger-toolbar {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto auto;
  gap: var(--sf-space-2);
}
.ledger-choices { display: grid; gap: var(--sf-space-3); min-width: 0; }
.filter-choice-options {
  display: flex;
  flex-wrap: wrap;
  gap: var(--sf-space-2);
  min-width: 0;
  padding: var(--sf-space-1);
  margin: calc(-1 * var(--sf-space-1));
}
.filter-choice {
  flex: none;
  min-height: var(--sf-control-height);
  border-radius: var(--sf-radius-pill);
  white-space: nowrap;
}
.filter-choice[aria-pressed="true"] {
  background: var(--sf-accent-gold-bg);
  color: var(--sf-accent-gold-text);
  box-shadow: inset 0 0 0 1px var(--sf-accent-gold-text);
}
.filter-list {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--sf-space-2);
}
.filter-list { padding: 0; margin: 0; list-style: none; }
.filter-list li {
  padding: var(--sf-space-1) var(--sf-space-2);
  border-radius: var(--sf-radius-sm);
  background: var(--sf-accent-orange-bg);
  color: var(--sf-accent-orange-text);
  overflow-wrap: anywhere;
  font-size: var(--sf-text-sm);
  font-weight: 500;
}
.ledger-actions { display: flex; flex-wrap: wrap; gap: var(--sf-space-2); }
.ledger-section-heading, .ledger-filter-summary {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: var(--sf-space-2) var(--sf-space-3);
}
.ledger-section-heading { align-items: baseline; }
.ledger-filter-summary { align-items: center; }
.ledger-count { color: var(--sf-secondary-text); font-size: var(--sf-text-sm); font-weight: 600; white-space: nowrap; }
.ledger-months {
  display: grid;
  gap: var(--sf-space-6);
  min-width: 0;
  margin-top: var(--sf-space-2);
  padding-top: var(--sf-space-4);
  border-top: 1px solid var(--sf-line);
}
.ledger-month { display: grid; gap: var(--sf-space-2); min-width: 0; }
.ledger-month h3 { font-size: var(--sf-text-base); font-family: var(--sf-font-ui); text-align: center; }
.ledger-category { display: inline-flex; align-items: center; gap: var(--sf-space-1); }
.ledger-category [data-category-icon] { color: var(--category-icon-color, var(--sf-muted)); }
.ledger-flags { display: inline-flex; flex-wrap: wrap; gap: var(--sf-space-1); margin-inline-start: var(--sf-space-1); }
.ledger-flag {
  padding: 0 var(--sf-space-1);
  border-radius: var(--sf-radius-sm);
  background: var(--sf-hover);
  color: var(--sf-muted);
  font-size: var(--sf-text-xs);
  font-weight: 600;
}
.ledger-detail { display: block; overflow-wrap: anywhere; }
.review-toggle { display: flex; max-width: 100%; padding-inline-start: 0; }
.ledger-edit { min-width: var(--sf-control-height); justify-content: center; }
.review-toggle[aria-busy="true"] { opacity: 0.65; }
.reviewed { color: var(--sf-status-positive); }
.needs-review { color: var(--sf-status-warning); }
.ledger-error { color: var(--sf-status-negative); }

@media (width < 40rem) {
  .ledger-content { gap: var(--sf-space-3); }
  .ledger-count { font-size: var(--sf-text-xs); }
  .filter-choice-options {
    flex-wrap: nowrap;
    overflow-x: auto;
    scrollbar-width: thin;
  }
}
</style>
