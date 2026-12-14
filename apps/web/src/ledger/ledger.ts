import type { CategoryColor } from '../components/budget'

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

/** The owner's choices. A null category means "use the automatic category from Plaid". */
export interface LedgerEdit {
  id: string
  categoryId: string | null
  excluded: boolean
  reviewed: boolean
}

export interface LedgerRow {
  id: string
  date: string
  description: string
  /** Positive is money out, negative is money in. */
  amountCents: number
  pending: boolean
  accountId: string
  /** The effective category: the owner's choice, otherwise the one mapped from Plaid. */
  categoryId: string | null
  categoryChosen: boolean
  excluded: boolean
  reviewed: boolean
}

export interface LedgerCategory {
  id: string
  name: string
  color: CategoryColor
  icon: string
  kind: 'expense' | 'income' | 'transfer'
}

export interface LedgerAccount {
  id: string
  name: string
  mask: string | null
  type: string
  institution: string
}

export interface LedgerView {
  accounts: LedgerAccount[]
  categories: LedgerCategory[]
  rows: LedgerRow[]
  truncated: boolean
}

export function emptyFilters(): LedgerFilter {
  return { search: '', account: 'all', from: '', through: '', category: 'all', review: 'all' }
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

/**
 * Category icons come from the API, so list every one the server seeds here: the icon bundler only
 * includes names that appear in source. Unknown names fall back to a tag.
 */
const knownCategoryIcons = new Set([
  'i-lucide-shopping-basket', 'i-lucide-utensils', 'i-lucide-shopping-bag', 'i-lucide-receipt-text',
  'i-lucide-car-front', 'i-lucide-plane', 'i-lucide-clapperboard', 'i-lucide-heart-pulse', 'i-lucide-wrench',
  'i-lucide-banknote', 'i-lucide-arrow-left-right',
])

export function categoryIcon(icon: string | undefined) {
  return icon && knownCategoryIcons.has(icon) ? icon : 'i-lucide-tag'
}
