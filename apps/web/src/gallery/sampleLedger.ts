import { computed, reactive } from 'vue'
import type { LedgerEdit, LedgerFilter, LedgerRow, LedgerView } from '../ledger/ledger'
import { sampleCategories, sampleTransactions } from './sampleData'

const accounts = [
  { id: 'checking', name: 'Everyday Checking', mask: '1234', type: 'checking', institution: 'Sample Credit Union' },
  { id: 'card', name: 'Household Card', mask: '4321', type: 'credit card', institution: 'Sample Card Issuer' },
]
const categories = sampleCategories.map(({ id, label, color, icon }) => ({ id, name: label, color, icon, kind: 'expense' as const }))
const extraRows = [
  { id: 'sample-payroll', date: '2026-12-15', description: 'Payroll', categoryId: null, amountCents: -245_000 },
  { id: 'sample-pending', date: '2026-12-30', description: 'Corner Coffee', categoryId: 'dining', amountCents: 650, pending: true },
  { id: 'sample-november', date: '2026-11-30', description: 'November Market', categoryId: 'groceries', amountCents: 2875 },
]
const transactions: LedgerRow[] = [...sampleTransactions, ...extraRows].map((row, index) => ({
  id: row.id,
  date: row.date,
  description: row.description,
  amountCents: row.amountCents,
  pending: 'pending' in row && row.pending === true,
  accountId: accounts[index % accounts.length].id,
  categoryId: row.categoryId || null,
  categoryChosen: false,
  excluded: false,
  reviewed: index % 2 === 0,
}))
const edits = reactive(new Map<string, LedgerEdit>())

function applyEdit(row: LedgerRow): LedgerRow {
  const edit = edits.get(row.id)
  if (!edit) return row
  return { ...row, ...edit, categoryId: edit.categoryId ?? row.categoryId, categoryChosen: edit.categoryId !== null }
}

export const sampleLedgerRows = computed(() => transactions.map(applyEdit))

export const sampleLedger: LedgerView = { accounts, categories, rows: transactions, truncated: false }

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
  edits.set(edit.id, edit)
}
