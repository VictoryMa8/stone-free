export type BankMode = 'synthetic' | 'sandbox'

export interface LinkAttempt {
  mode: BankMode
  linkToken: string
  attempt: string
}

export interface AccountCoverage {
  id: string
  name: string
  mask: string | null
  type: string
  postedCount: number
  firstPostedOn: string | null
  lastPostedOn: string | null
}

export type SyncState = 'synced' | 'syncing' | 'queued' | 'retrying' | 'stale' | 'reconnect'

export interface BankConnectionStatus {
  historyComplete: boolean
  syncedAt: string | null
  state: SyncState
  retryAt: string | null
  stale: boolean
}

export interface Workspace {
  mode: BankMode
  connection: BankConnectionStatus | null
  accounts: AccountCoverage[]
  transactions: { id: string; date: string; description: string; account: string; amountCents: number }[]
}

export class BankApiError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message)
  }
}

export async function bankRequest<T>(path: string, body?: object, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`/api/${path}`, {
    method: body ? 'POST' : 'GET',
    headers: body ? { 'Content-Type': 'application/json', 'X-Stone-Free': '1' } : undefined,
    body: body ? JSON.stringify(body) : undefined,
    cache: 'no-store',
    signal,
  })

  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    const message = response.status === 429 ? 'Too many sign-in attempts. Try again in a minute.'
      : problem?.detail ?? 'Stone Free could not complete that request. Try again.'
    throw new BankApiError(response.status, message)
  }

  if (response.status === 204) return undefined as T

  if (response.headers.get('content-type')?.startsWith('text/html')) {
    throw new BankApiError(response.status,
      'Live workspace data needs the Stone Free API. Open the app from the API server.')
  }

  return response.json()
}
