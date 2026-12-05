<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import BankConnection from '../components/BankConnection.vue'
import TransactionTable from '../components/TransactionTable.vue'
import OwnerSignIn from './OwnerSignIn.vue'
import { bankRequest, BankApiError } from './api'
import type { LinkAttempt, Workspace } from './api'
import { openPlaidLink } from './plaidLink'

const workspace = ref<Workspace>()
const error = ref('')
const notice = ref('')
const heading = ref<HTMLElement>()
const busy = ref(false)
const loading = ref(true)
const needsSignIn = ref(false)
const fixtureOpen = ref(false)
const fixtureAttempt = ref<LinkAttempt>()
const fixtureReconnect = ref(false)
let timer: number | undefined
let poll: AbortController | undefined
let linkTrigger: HTMLElement | undefined
let waitingForImport = false

const connection = computed(() => workspace.value?.connection)
const state = computed(() => connection.value?.state ?? 'unlinked')
const providerName = computed(() => workspace.value?.mode === 'sandbox' ? 'Plaid Sandbox' : 'Synthetic Bank')
const dateFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeStyle: 'short' })
const lastSynced = computed(() => {
  const syncedAt = connection.value?.syncedAt
  if (syncedAt) return `Last Successful Sync · ${dateFormat.format(new Date(syncedAt))}`
  if (connection.value) return 'First sync has yet to complete.'
})
const detail = computed(() => {
  const current = connection.value
  if (!current) return 'Connect a test account to import posted USD transactions.'
  switch (current.state) {
    case 'queued': return 'Waiting for the next sync.'
    case 'syncing': return 'Checking for new transactions.'
    case 'retrying': return current.retryAt
      ? `The last attempt failed. Next retry ${dateFormat.format(new Date(current.retryAt))}.`
      : 'The last attempt failed. Another attempt is queued.'
    case 'stale': return 'A fresh update is due. Import transactions to request one now.'
    case 'reconnect': return 'Authorize this bank again to resume syncing.'
    case 'synced': return current.historyComplete ? 'Transaction history is up to date.'
      : 'The bank is still preparing transaction history.'
  }
})
const rows = computed(() => workspace.value?.transactions.map((row) => ({
  ...row, categoryId: row.account, categoryLabel: row.account,
})) ?? [])

function stopPolling() {
  window.clearTimeout(timer)
  poll?.abort()
  poll = undefined
}

function updateWorkspace(value: Workspace) {
  workspace.value = value
  if (waitingForImport && value.connection?.state === 'synced') {
    waitingForImport = false
    if (value.connection.historyComplete)
      notice.value = `Import complete. ${rows.value.length} posted transactions stored.`
  }
  if (value.connection?.state === 'reconnect') waitingForImport = false
}

function schedulePoll() {
  window.clearTimeout(timer)
  if (!connection.value) return
  const active = state.value === 'queued' || state.value === 'syncing'
  const delay = active ? 1000 : state.value === 'retrying' ? 5000 : 15_000
  timer = window.setTimeout(async () => {
    if (busy.value) {
      schedulePoll()
      return
    }
    const request = new AbortController()
    poll = request
    try {
      const value = await bankRequest<Workspace>('bank', undefined, request.signal)
      if (!request.signal.aborted) updateWorkspace(value)
    } catch (cause) {
      if (request.signal.aborted) return
      if (cause instanceof BankApiError && cause.status === 401) {
        fail(cause)
        return
      }
    }
    if (!request.signal.aborted) schedulePoll()
  }, delay)
}

function fail(cause: unknown) {
  stopPolling()
  if (cause instanceof BankApiError && cause.status === 401) {
    workspace.value = undefined
    notice.value = ''
    needsSignIn.value = true
    return
  }
  error.value = cause instanceof BankApiError || cause instanceof Error
    ? cause.message : 'Stone Free could not complete that request.'
}

async function loadWorkspace() {
  loading.value = true
  error.value = ''
  try {
    updateWorkspace(await bankRequest<Workspace>('bank'))
    needsSignIn.value = false
    schedulePoll()
  } catch (cause) {
    fail(cause)
  } finally {
    loading.value = false
  }
}

async function signOut() {
  stopPolling()
  waitingForImport = false
  error.value = ''
  busy.value = true
  try {
    await bankRequest('sign-out', {})
    workspace.value = undefined
    notice.value = ''
    needsSignIn.value = true
    await nextTick()
    heading.value?.focus()
  } catch (cause) {
    fail(cause)
  } finally {
    busy.value = false
  }
}

async function finishLink(attempt: LinkAttempt, publicToken: string, reconnect: boolean) {
  waitingForImport = true
  if (reconnect) {
    updateWorkspace(await bankRequest<Workspace>('bank/reconnect/complete', { attempt: attempt.attempt }))
  } else {
    await bankRequest('bank/exchange', { attempt: attempt.attempt, publicToken })
    updateWorkspace(await bankRequest<Workspace>('bank'))
  }
  await nextTick()
  heading.value?.focus()
}

async function openLink(event: MouseEvent, reconnect = false) {
  linkTrigger = event.currentTarget instanceof HTMLElement ? event.currentTarget : undefined
  stopPolling()
  error.value = ''
  notice.value = ''
  busy.value = true
  try {
    const attempt = await bankRequest<LinkAttempt>(reconnect ? 'bank/reconnect' : 'bank/link', {})
    if (attempt.mode === 'synthetic') {
      fixtureAttempt.value = attempt
      fixtureReconnect.value = reconnect
      fixtureOpen.value = true
    } else {
      const result = await openPlaidLink(attempt.linkToken)
      if (result) await finishLink(attempt, result.publicToken, reconnect)
      else notice.value = reconnect ? 'Bank reconnect cancelled.' : 'Bank connection cancelled.'
    }
  } catch (cause) {
    fail(cause)
    if (workspace.value) await refreshAfterLinkError()
  } finally {
    busy.value = false
    if (!fixtureOpen.value) {
      schedulePoll()
      await nextTick()
      if (state.value === 'unlinked' || state.value === 'reconnect') linkTrigger?.focus()
    }
  }
}

function afterFixtureClose() {
  fixtureAttempt.value = undefined
  if (!busy.value && (state.value === 'unlinked' || state.value === 'reconnect')) linkTrigger?.focus()
  schedulePoll()
}

async function refreshAfterLinkError() {
  try {
    updateWorkspace(await bankRequest<Workspace>('bank'))
  } catch {
    // Keep the original error visible.
  }
}

async function confirmFixture() {
  const attempt = fixtureAttempt.value
  fixtureOpen.value = false
  fixtureAttempt.value = undefined
  if (!attempt) return

  busy.value = true
  try {
    await finishLink(attempt, attempt.linkToken, fixtureReconnect.value)
  } catch (cause) {
    fail(cause)
    if (workspace.value) await refreshAfterLinkError()
  } finally {
    busy.value = false
    schedulePoll()
  }
}

async function importTransactions() {
  stopPolling()
  busy.value = true
  waitingForImport = true
  error.value = ''
  notice.value = ''
  try {
    updateWorkspace(await bankRequest<Workspace>('bank/import', {}))
  } catch (cause) {
    waitingForImport = false
    fail(cause)
  } finally {
    busy.value = false
    schedulePoll()
  }
}

onMounted(loadWorkspace)
onUnmounted(stopPolling)
</script>

<template>
  <div class="bank-page">
    <div class="bank-intro">
      <h1 ref="heading" class="sf-page-title" tabindex="-1">
        Connect a Bank <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-page-heading-icon" />
      </h1>
      <p v-if="workspace" class="sf-muted">{{ providerName }} · Local owner workspace</p>
    </div>
    <Teleport to="#page-header-actions">
      <UButton v-if="workspace" label="Sign Out" color="secondary" variant="outline" class="sf-control" :disabled="busy" @click="signOut" />
    </Teleport>

    <p v-if="error" class="bank-error" role="alert">{{ error }}</p>
    <p v-if="loading" role="status">Opening the owner workspace…</p>
    <OwnerSignIn v-else-if="needsSignIn" @signed-in="loadWorkspace" />
    <template v-else-if="workspace">
      <BankConnection :name="providerName" :state="state" :detail="detail" :accounts="workspace.accounts"
        :busy="busy" :last-synced="lastSynced" @connect="openLink($event)" @reconnect="openLink($event, true)"
        @import="importTransactions" />
      <p v-if="notice" role="status">{{ notice }}</p>

      <section v-if="connection" aria-labelledby="posted-transactions-title">
        <UCard class="sf-panel">
          <div class="bank-stack">
            <div>
              <h2 id="posted-transactions-title">Posted Transactions</h2>
              <p class="sf-number bank-count">{{ rows.length }} stored · USD</p>
            </div>
            <TransactionTable :rows="rows" context-heading="Account" date-with-year flush>
              <template #empty>
                {{ connection.historyComplete ? 'No posted USD transactions were returned.' : 'Posted transactions will appear as history imports.' }}
              </template>
            </TransactionTable>
          </div>
        </UCard>
      </section>
    </template>
    <div v-else><UButton label="Try Again" class="sf-control" @click="loadWorkspace" /></div>

    <UModal v-model:open="fixtureOpen" :title="fixtureReconnect ? 'Reconnect the Synthetic Bank' : 'Connect the Synthetic Bank'"
      :description="fixtureReconnect ? 'Restore access to the existing sample accounts.' : 'Import sample checking and savings accounts into the local workspace.'"
      :ui="{ footer: 'flex-wrap justify-end' }"
      @after:leave="afterFixtureClose">
      <template #footer>
        <UButton label="Cancel" variant="ghost" class="sf-control" @click="fixtureOpen = false" />
        <UButton :label="fixtureReconnect ? 'Reconnect Sample Accounts' : 'Connect Sample Accounts'" class="sf-control" @click="confirmFixture" />
      </template>
    </UModal>
  </div>
</template>

<style scoped>
.bank-page { display: grid; gap: var(--sf-space-5); padding-block: var(--sf-space-8); }
.bank-intro { text-align: center; }
.bank-intro p { margin-top: var(--sf-space-2); }
.bank-stack { display: grid; gap: var(--sf-space-4); min-width: 0; }
.bank-count { color: var(--sf-secondary-text); font-size: var(--sf-text-sm); font-weight: 600; }
.bank-error { color: var(--sf-status-negative); }

@media (width < 40rem) {
  .bank-page { gap: var(--sf-space-4); padding-block: var(--sf-space-5); }
}
</style>
