import { ref } from 'vue'

export class ApiError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message)
  }
}

/** Set when any request comes back 401. The router sends the person to sign-in. */
export const sessionLost = ref(false)

/** Bumped after a sync changes workspace data, so open pages can reload. */
export const dataVersion = ref(0)

type Method = 'GET' | 'POST' | 'PUT' | 'DELETE'

export async function api<T>(path: string, options: { method?: Method; body?: object; signal?: AbortSignal } = {}): Promise<T> {
  const method = options.method ?? (options.body ? 'POST' : 'GET')
  const response = await fetch(`/api/${path}`, {
    method,
    headers: method === 'GET' ? undefined : { 'Content-Type': 'application/json', 'X-Stone-Free': '1' },
    body: options.body ? JSON.stringify(options.body) : method === 'GET' ? undefined : '{}',
    cache: 'no-store',
    signal: options.signal,
  })

  if (response.status === 401) sessionLost.value = true
  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    throw new ApiError(response.status, problem?.detail ?? 'Stone Free could not complete that request. Try again.')
  }
  if (response.status === 204) return undefined as T
  if (response.headers.get('content-type')?.startsWith('text/html')) {
    throw new ApiError(response.status, 'Stone Free needs its API. Start the API server and try again.')
  }
  return response.json()
}

export function errorMessage(cause: unknown, fallback: string) {
  return cause instanceof Error ? cause.message : fallback
}
