import { computed, reactive } from 'vue'
import type { LedgerEdit, LedgerFilter, LedgerView } from '../ledger/ledger'
import { sampleCategories, sampleTransactions } from './sampleData'

const accounts = [
  { id: 'checking', name: 'Everyday checking', mask: '1234', type: 'checking' },
  { id: 'card', name: 'Household card', mask: '5678', type: 'credit card' },
]
const olderTransaction = {
  id: 'sample-november', date: '2026-11-30', description: 'November market',
  categoryId: 'groceries', categoryLabel: 'Groceries', amountCents: 2875,
}
const transactions = [...sampleTransactions, olderTransaction].map((row, index) => ({
  ...row,
  accountId: accounts[index % accounts.length].id,
  account: accounts[index % accounts.length].name,
  mask: accounts[index % accounts.length].mask,
  reviewed: index % 2 === 0,
}))
const edits = reactive(new Map<string, LedgerEdit>())
export const sampleLedgerRows = computed(() => transactions.map(row => ({ ...row, ...edits.get(row.id) })))

export const sampleLedger: LedgerView = { accounts, categories: [...sampleCategories], rows: transactions }

export async function loadSampleLedger(filter: LedgerFilter): Promise<LedgerView> {
  const query = filter.search.toLowerCase()
  const rows = sampleLedgerRows.value.filter(row =>
    row.description.toLowerCase().includes(query)
    && (!filter.account || row.accountId === filter.account)
    && (!filter.from || row.date >= filter.from)
    && (!filter.through || row.date <= filter.through)
    && (!filter.category || (row.categoryId ?? 'uncategorized') === filter.category)
    && (!filter.review || row.reviewed === (filter.review === 'reviewed')),
  )
  return { ...sampleLedger, rows }
}

export async function annotateSampleLedger(edit: LedgerEdit) {
  edits.set(edit.id, { ...edits.get(edit.id), ...edit })
}
