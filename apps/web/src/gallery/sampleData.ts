import type { BudgetCategory } from '../components/budget'
import type { TransactionRow } from '../components/TransactionTable.vue'

export const sampleCategories = [
  { id: 'groceries', label: 'Groceries', color: 'groceries', plannedCents: 35000 },
  { id: 'dining', label: 'Dining', color: 'dining', plannedCents: 18000 },
  { id: 'bills', label: 'Bills', color: 'bills', plannedCents: 16000 },
  { id: 'transit', label: 'Transit', color: 'transit', plannedCents: 11000 },
] as const satisfies readonly Omit<BudgetCategory, 'spentCents'>[]

export const sampleTransactions: readonly TransactionRow[] = [
  { id: 'sample-6', date: '2026-12-29', description: 'Oak Street Market', categoryId: 'groceries', categoryLabel: 'Groceries', amountCents: 18000 },
  { id: 'sample-5', date: '2026-12-22', description: 'Sunday Table', categoryId: 'dining', categoryLabel: 'Dining', amountCents: 12500 },
  { id: 'sample-4', date: '2026-12-16', description: 'City Transit Pass', categoryId: 'transit', categoryLabel: 'Transit', amountCents: 7500 },
  { id: 'sample-3', date: '2026-12-12', description: 'Corner Market', categoryId: 'groceries', categoryLabel: 'Groceries', amountCents: 14000 },
  { id: 'sample-2', date: '2026-12-09', description: 'Poppy Kitchen', categoryId: 'dining', categoryLabel: 'Dining', amountCents: 8500 },
  { id: 'sample-1', date: '2026-12-03', description: 'Electric bill', categoryId: 'bills', categoryLabel: 'Bills', amountCents: 12000 },
]
