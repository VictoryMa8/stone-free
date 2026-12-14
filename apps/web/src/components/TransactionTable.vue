<script lang="ts">
export interface TransactionRow {
  id: string
  date: string
  description: string
  categoryId: string
  categoryLabel: string
  amountCents: number
}
</script>

<script setup lang="ts" generic="Row extends TransactionRow">
import { computed, useSlots } from 'vue'
import type { TableColumn } from '@nuxt/ui'
import UButton from '@nuxt/ui/components/Button.vue'
import UTable from '@nuxt/ui/components/Table.vue'
import { formatTransactionAmount } from './formatMoney'

const props = withDefaults(defineProps<{
  rows: readonly Row[]
  contextHeading?: string
  caption?: string
  dateWithYear?: boolean
  dateProminent?: boolean
  flush?: boolean
}>(), { contextHeading: 'Category', caption: 'Transactions' })
const emit = defineEmits<{ clearFilters: [] }>()

defineSlots<{
  category?: (props: { row: Row }) => unknown
  details?: (props: { row: Row }) => unknown
  actions?: (props: { row: Row }) => unknown
  empty?: () => unknown
}>()
const slots = useSlots()
const dateFormat = computed(() => new Intl.DateTimeFormat('en-US', {
  month: props.dateProminent ? 'long' : 'short', day: 'numeric', year: props.dateWithYear ? 'numeric' : undefined, timeZone: 'UTC',
}))
const extraColumn = { class: { th: 'max-[40rem]:hidden', td: 'max-[40rem]:hidden' } }
const dateColumn: TableColumn<Row> = { accessorKey: 'date', header: 'Date', meta: extraColumn }
const descriptionColumn: TableColumn<Row> = {
  accessorKey: 'description',
  header: 'Description',
  meta: { class: { td: 'transaction-description-column' } },
}
const columns = computed<TableColumn<Row>[]>(() => [
  ...(props.dateProminent ? [dateColumn, descriptionColumn] : [descriptionColumn, dateColumn]),
  { accessorKey: 'categoryLabel', header: props.contextHeading, meta: extraColumn },
  ...(slots.details ? [{ id: 'details', header: 'Account and Review', meta: extraColumn }] : []),
  {
    accessorKey: 'amountCents',
    header: 'Amount',
    meta: { class: { th: 'text-right transaction-amount-column', td: 'text-right transaction-amount-column' } },
  },
  ...(slots.actions ? [{
    id: 'actions',
    header: 'Actions',
    meta: {
      class: {
        th: `transaction-actions-column text-right ${props.dateProminent ? extraColumn.class.th : ''}`,
        td: `transaction-actions-column text-right ${props.dateProminent ? extraColumn.class.td : ''}`,
      },
    },
  }] : []),
])
</script>

<template>
  <div :class="{ 'date-prominent': dateProminent, 'transaction-table-flush': flush }">
    <UTable
      :data="rows"
      :columns="columns"
      :get-row-id="row => row.id"
      :caption="caption"
      :ui="{
        root: flush ? '' : 'rounded-[var(--sf-radius-md)] border border-default',
        caption: 'sr-only',
        thead: ['border-b border-default', !flush && 'bg-muted', dateProminent && 'max-[40rem]:sr-only'].filter(Boolean).join(' '),
        separator: 'hidden',
        th: 'px-2 py-3 sm:px-4',
        td: 'px-2 py-3 text-default whitespace-normal sm:px-4',
      }"
    >
      <template #description-header>
        <span :class="{ 'sr-only': dateProminent }">Description</span>
      </template>
      <template #amountCents-header>
        <span :class="{ 'sr-only': dateProminent }">Amount</span>
      </template>
      <template #description-cell="{ row }">
        <strong class="transaction-description">{{ row.original.description }}</strong>
        <time v-if="dateProminent" :datetime="row.original.date" class="mobile-posted-date sf-number">
          {{ dateFormat.format(new Date(row.original.date)) }}
        </time>
        <span class="transaction-meta sf-muted">
          <template v-if="!dateProminent">
            <time :datetime="row.original.date">{{ dateFormat.format(new Date(row.original.date)) }}</time> ·
          </template>
          <slot name="category" :row="row.original">{{ row.original.categoryLabel }}</slot>
          <slot name="details" :row="row.original" />
        </span>
      </template>
      <template #date-cell="{ row }">
        <time :datetime="row.original.date" class="posted-date sf-number">
          {{ dateFormat.format(new Date(row.original.date)) }}
        </time>
      </template>
      <template #categoryLabel-cell="{ row }">
        <slot name="category" :row="row.original">{{ row.original.categoryLabel }}</slot>
      </template>
      <template #details-cell="{ row }"><slot name="details" :row="row.original" /></template>
      <template #actions-cell="{ row }"><slot name="actions" :row="row.original" /></template>
      <template #amountCents-cell="{ row }">
        <span class="transaction-amount sf-number" :class="{ 'is-inflow': row.original.amountCents < 0 }">
          {{ formatTransactionAmount(row.original.amountCents) }}
        </span>
        <div v-if="dateProminent && slots.actions" class="transaction-mobile-actions">
          <slot name="actions" :row="row.original" />
        </div>
      </template>
      <template #empty>
        <div class="transaction-empty">
          <slot name="empty">
            <p>No transactions match these filters.</p>
            <UButton label="Clear Filters" color="secondary" variant="ghost" class="sf-control" @click="emit('clearFilters')" />
          </slot>
        </div>
      </template>
    </UTable>
  </div>
</template>

<style scoped>
.transaction-description, .transaction-meta { overflow-wrap: anywhere; }
.mobile-posted-date, .transaction-mobile-actions { display: none; }
.transaction-amount { white-space: nowrap; }
.transaction-amount.is-inflow { color: var(--sf-status-positive); }
.date-prominent .posted-date, .mobile-posted-date {
  font-size: var(--sf-text-base);
  font-weight: 600;
  white-space: nowrap;
}
.date-prominent .transaction-description, .date-prominent .transaction-amount {
  font-size: 1.125rem;
  font-weight: 650;
}
.date-prominent :deep([data-slot="td"]) { padding-block: var(--sf-space-4); }
.transaction-meta { display: none; font-size: var(--sf-text-xs); }

.transaction-table-flush :deep(tr > :first-child) { padding-inline-start: 0; }
.transaction-table-flush :deep(tr > :last-child) { padding-inline-end: 0; }
.transaction-table-flush :deep(.transaction-amount-column) { padding-inline-end: var(--sf-space-2); }
.transaction-table-flush :deep(.transaction-actions-column) { width: 1%; padding-inline-start: 0; }
.transaction-empty { padding: var(--sf-space-4); text-align: center; }

@media (width < 40rem) {
  .transaction-meta, .mobile-posted-date { display: block; }
  .date-prominent :deep(table) { table-layout: fixed; width: 100%; }
  .date-prominent :deep([data-slot="td"]) { padding-block: var(--sf-space-3); vertical-align: top; }
  .date-prominent :deep(.transaction-amount-column) { width: 38%; }
  .transaction-table-flush.date-prominent :deep(.transaction-description-column) { padding-inline-start: 0; }
  .transaction-table-flush.date-prominent :deep(.transaction-amount-column) { padding-inline-end: 0; }
  .date-prominent .transaction-amount { white-space: normal; overflow-wrap: anywhere; }
  .transaction-mobile-actions { display: block; }
  .mobile-posted-date { margin-block: var(--sf-space-1) var(--sf-space-2); white-space: normal; }
}
</style>
