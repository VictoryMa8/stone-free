import type { BudgetCategory } from '../components/budget'
import type { TransactionRow } from '../components/TransactionTable.vue'
import type { Item } from '../accounts/accounts'

export const sampleCategories = [
  { id: 'groceries', label: 'Groceries', color: 'ultramarine', icon: 'i-lucide-shopping-basket', plannedCents: 35000 },
  { id: 'dining', label: 'Dining', color: 'poppy', icon: 'i-lucide-utensils', plannedCents: 18000 },
  { id: 'bills', label: 'Bills & Utilities', color: 'teal', icon: 'i-lucide-receipt-text', plannedCents: 16000 },
  { id: 'transport', label: 'Transportation', color: 'ochre', icon: 'i-lucide-car-front', plannedCents: 11000 },
] as const satisfies readonly (Omit<BudgetCategory, 'spentCents'> & { icon: string })[]

export const sampleTransactions: readonly TransactionRow[] = [
  { id: 'sample-6', date: '2026-12-29', description: 'Oak Street Market', categoryId: 'groceries', categoryLabel: 'Groceries', amountCents: 18000 },
  { id: 'sample-5', date: '2026-12-22', description: 'Sunday Table', categoryId: 'dining', categoryLabel: 'Dining', amountCents: 12500 },
  { id: 'sample-4', date: '2026-12-16', description: 'City Transit Pass', categoryId: 'transport', categoryLabel: 'Transportation', amountCents: 7500 },
  { id: 'sample-3', date: '2026-12-12', description: 'Corner Market', categoryId: 'groceries', categoryLabel: 'Groceries', amountCents: 14000 },
  { id: 'sample-2', date: '2026-12-09', description: 'Poppy Kitchen', categoryId: 'dining', categoryLabel: 'Dining', amountCents: 8500 },
  { id: 'sample-1', date: '2026-12-03', description: 'Electric bill', categoryId: 'bills', categoryLabel: 'Bills & Utilities', amountCents: 12000 },
]

const synced = '2026-12-29T17:41:00Z'

export const sampleItems: Item[] = [
  {
    id: 'item-credit-union', institutionName: 'Sample Credit Union', status: 'ok', errorCode: null, historyReady: true,
    lastSyncedAt: synced,
    accounts: [
      { id: 'checking', name: 'Everyday Checking', mask: '1234', type: 'depository', subtype: 'checking',
        currentBalanceCents: 248_310, availableBalanceCents: 248_310, balancesAt: synced, transactionCount: 412 },
      { id: 'savings', name: 'Rainy Day Savings', mask: '5678', type: 'depository', subtype: 'savings',
        currentBalanceCents: 1_200_000, availableBalanceCents: 1_200_000, balancesAt: synced, transactionCount: 9 },
    ],
  },
  {
    id: 'item-card', institutionName: 'Sample Card Issuer', status: 'login_required', errorCode: 'ITEM_LOGIN_REQUIRED',
    historyReady: true, lastSyncedAt: '2026-12-20T15:02:00Z',
    accounts: [
      { id: 'card', name: 'Household Card', mask: '4321', type: 'credit', subtype: 'credit card',
        currentBalanceCents: 61_255, availableBalanceCents: null, balancesAt: synced, transactionCount: 230 },
    ],
  },
  {
    id: 'item-new', institutionName: 'Sample Bank', status: 'ok', errorCode: null, historyReady: false,
    lastSyncedAt: synced, accounts: [],
  },
  {
    id: 'item-error', institutionName: 'Sample Savings Bank', status: 'error', errorCode: 'INSTITUTION_DOWN',
    historyReady: true, lastSyncedAt: '2026-12-28T09:12:00Z', accounts: [],
  },
]
