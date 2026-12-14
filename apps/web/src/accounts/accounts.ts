import { api, dataVersion } from '../api'

export type ItemStatus = 'ok' | 'login_required' | 'error'

export interface Account {
  id: string
  name: string
  mask: string | null
  type: string
  subtype: string | null
  currentBalanceCents: number | null
  availableBalanceCents: number | null
  balancesAt: string | null
  transactionCount: number
}

/** One institution connection (a Plaid Item). */
export interface Item {
  id: string
  institutionName: string
  status: ItemStatus
  errorCode: string | null
  historyReady: boolean
  lastSyncedAt: string | null
  accounts: Account[]
}

export interface AccountsView {
  items: Item[]
}

let openSync: Promise<AccountsView> | undefined

/** Syncs stale Items once per app session, the first time a signed-in page needs data. */
export function syncOnOpen() {
  return openSync ??= sync(false).catch((cause) => {
    openSync = undefined
    throw cause
  })
}

export async function sync(force: boolean) {
  const view = await api<AccountsView>('sync', { body: { force } })
  dataVersion.value++
  return view
}

export function resetSyncOnOpen() {
  openSync = undefined
}

export function accountKind(account: Pick<Account, 'type' | 'subtype'>) {
  return account.subtype ?? account.type
}

/** Credit and loan balances are owed, so they count against net worth. */
export function isLiability(account: Pick<Account, 'type'>) {
  return account.type === 'credit' || account.type === 'loan'
}

const accountIcons: Record<string, string> = {
  checking: 'i-lucide-wallet',
  savings: 'i-lucide-piggy-bank',
  'credit card': 'i-lucide-credit-card',
  credit: 'i-lucide-credit-card',
  brokerage: 'i-lucide-chart-no-axes-combined',
  investment: 'i-lucide-chart-no-axes-combined',
  loan: 'i-lucide-landmark',
}

export function accountIcon(type: string) {
  return accountIcons[type] ?? 'i-lucide-landmark'
}

export function accountLabel(name: string, mask: string | null) {
  return mask ? `${name} · ••${mask}` : name
}

export function itemState(item: Item, syncing: boolean) {
  if (item.status === 'login_required') return 'reconnect' as const
  if (syncing) return 'syncing' as const
  if (item.status === 'error') return 'error' as const
  return item.historyReady ? 'synced' as const : 'importing' as const
}

const syncedFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeStyle: 'short' })

export function itemDetail(item: Item) {
  switch (item.status) {
    case 'login_required': return 'The bank needs you to sign in again before Stone Free can import more transactions.'
    case 'error': return `The last sync failed (${item.errorCode ?? 'unknown error'}). Stone Free will try again.`
    default: return item.historyReady ? 'Transactions are up to date.' : 'The bank is still preparing your transaction history.'
  }
}

export function lastSyncedLabel(item: Item) {
  return item.lastSyncedAt ? `Last synced ${syncedFormat.format(new Date(item.lastSyncedAt))}` : 'Not synced yet'
}
