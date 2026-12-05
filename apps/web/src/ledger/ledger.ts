export interface PostedDates {
  from: string
  through: string
}

export interface LedgerFilter extends PostedDates {
  search: string
  account: string
  category: string
  review: string
}

export interface LedgerEdit {
  id: string
  categoryId?: string | null
  reviewed: boolean
}

export interface LedgerRow extends LedgerEdit {
  categoryId: string | null
  date: string
  description: string
  amountCents: number
  account: string
  mask: string | null
}

export interface LedgerView {
  accounts: { id: string; name: string; mask: string | null; type: string }[]
  categories: { id: string; label: string }[]
  rows: LedgerRow[]
}

export function emptyFilters(): LedgerFilter {
  return { search: '', account: 'all', from: '', through: '', category: 'all', review: 'all' }
}

export function accountLabel(name: string, mask: string | null) {
  return mask ? `${name} · ••${mask}` : name
}

const shortDate = new Intl.DateTimeFormat('en-US', {
  month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC',
})

export function postedDateLabel(from: string, through: string) {
  if (from && through) return shortDate.formatRange(new Date(from), new Date(through))
  if (from) return `From ${shortDate.format(new Date(from))}`
  if (through) return `Through ${shortDate.format(new Date(through))}`
  return ''
}

const categoryIcons: Record<string, string> = {
  groceries: 'i-lucide-shopping-basket',
  dining: 'i-lucide-utensils',
  bills: 'i-lucide-receipt-text',
  transit: 'i-lucide-train-front',
}

const accountIcons: Record<string, string> = {
  checking: 'i-lucide-wallet',
  savings: 'i-lucide-piggy-bank',
  'credit card': 'i-lucide-credit-card',
  brokerage: 'i-lucide-chart-no-axes-combined',
}

export function categoryIcon(id: string | null) {
  return (id && categoryIcons[id]) || 'i-lucide-tag'
}

export function accountIcon(type: string) {
  return accountIcons[type] || 'i-lucide-landmark'
}
