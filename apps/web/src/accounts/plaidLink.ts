interface PlaidHandler {
  open(): void
  destroy(): void
}

interface PlaidLink {
  create(options: {
    token: string
    onSuccess: (publicToken: string) => void
    onExit: (error: unknown) => void
  }): PlaidHandler
}

declare global {
  interface Window {
    Plaid?: PlaidLink
  }
}

let loading: Promise<PlaidLink> | undefined

function loadPlaid(): Promise<PlaidLink> {
  if (window.Plaid) return Promise.resolve(window.Plaid)

  return loading ??= new Promise<PlaidLink>((resolve, reject) => {
    const script = document.createElement('script')
    const fail = () => {
      window.clearTimeout(timeout)
      script.remove()
      reject(new Error('Plaid Link could not load. Try connecting again.'))
    }
    const timeout = window.setTimeout(fail, 15_000)
    script.src = 'https://cdn.plaid.com/link/v2/stable/link-initialize.js'
    script.async = true
    script.onload = () => {
      if (!window.Plaid) return fail()
      window.clearTimeout(timeout)
      resolve(window.Plaid)
    }
    script.onerror = fail
    document.head.append(script)
  }).catch((error) => {
    loading = undefined
    throw error
  })
}

export async function openPlaidLink(token: string, signal: AbortSignal): Promise<{ publicToken: string } | null> {
  const plaid = await loadPlaid()
  if (signal.aborted) return null

  return new Promise((resolve, reject) => {
    let closed = false
    function close() {
      if (closed) return
      closed = true
      signal.removeEventListener('abort', cancel)
      handler.destroy()
    }
    function cancel() {
      resolve(null)
      close()
    }
    const handler = plaid.create({
      token,
      onSuccess: (publicToken) => {
        resolve({ publicToken })
        close()
      },
      onExit: (error) => {
        if (error) reject(new Error('Plaid Link closed with an error. Try connecting again.'))
        else resolve(null)
        close()
      },
    })
    signal.addEventListener('abort', cancel, { once: true })
    try {
      handler.open()
    } catch (error) {
      reject(error)
      close()
    }
  })
}
