<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import { onBeforeRouteLeave, RouterLink, useRoute, useRouter } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import USelectMenu from '@nuxt/ui/components/SelectMenu.vue'
import BankConnection from '../components/BankConnection.vue'
import TransactionTable from '../components/TransactionTable.vue'
import WorkspaceSkeleton from '../components/WorkspaceSkeleton.vue'
import { themePreference, type ThemePreference } from '../theme/preference'
import { signInLocation } from '../router'
import { bankRequest, BankApiError } from './api'
import type { LinkAttempt, Workspace } from './api'
import { openPlaidLink } from './plaidLink'

const themes = [
  { label: 'System', value: 'system', icon: 'i-lucide-monitor' },
  { label: 'Light', value: 'light', icon: 'i-lucide-sun' },
  { label: 'Dark', value: 'dark', icon: 'i-lucide-moon' },
] satisfies { label: string; value: ThemePreference; icon: string }[]

const workspace = ref<Workspace>()
const route = useRoute()
const router = useRouter()
const error = ref('')
const notice = ref('')
const heading = ref<HTMLElement>()
const busy = ref(false)
const loading = ref(true)
const needsSignIn = ref(false)
const fixtureOpen = ref(false)
const fixtureAttempt = ref<LinkAttempt>()
const fixtureReconnect = ref(false)
const pageLifetime = new AbortController()
let timer: number | undefined
let poll: AbortController | undefined
let signingOut: Promise<void> | undefined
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
  if (pageLifetime.signal.aborted || !connection.value) return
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
  if (pageLifetime.signal.aborted) return
  stopPolling()
  if (cause instanceof BankApiError && cause.status === 401) {
    workspace.value = undefined
    notice.value = ''
    needsSignIn.value = true
    if (route.query.googleSignIn === 'failed') void router.replace(signInLocation(route))
    return
  }
  error.value = cause instanceof BankApiError || cause instanceof Error
    ? cause.message : 'Stone Free could not complete that request.'
}

async function loadWorkspace() {
  loading.value = true
  error.value = ''
  try {
    updateWorkspace(await bankRequest<Workspace>('bank', undefined, pageLifetime.signal))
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
  signingOut = bankRequest<void>('sign-out', {})
  try {
    await signingOut
    workspace.value = undefined
    notice.value = ''
    needsSignIn.value = true
    await router.replace(signInLocation(route))
  } catch (cause) {
    fail(cause)
  } finally {
    signingOut = undefined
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
    if (pageLifetime.signal.aborted) return
    if (attempt.mode === 'synthetic') {
      fixtureAttempt.value = attempt
      fixtureReconnect.value = reconnect
      fixtureOpen.value = true
    } else {
      const result = await openPlaidLink(attempt.linkToken, pageLifetime.signal)
      if (pageLifetime.signal.aborted) return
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
  if (pageLifetime.signal.aborted) return
  try {
    updateWorkspace(await bankRequest<Workspace>('bank', undefined, pageLifetime.signal))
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
onBeforeRouteLeave(() => signingOut?.catch(() => {}))
onUnmounted(() => {
  pageLifetime.abort()
  stopPolling()
})
</script>

<template>
  <div class="settings-page">
    <div class="settings-heading">
      <h1 ref="heading" tabindex="-1" class="sf-section-title">
        Settings <UIcon name="i-lucide-settings" aria-hidden="true" class="sf-section-icon" />
      </h1>
      <UButton v-if="workspace" label="Sign Out" icon="i-lucide-log-out" color="secondary" variant="outline"
        class="sf-control" :disabled="busy" @click="signOut" />
    </div>

    <section id="bank-connections" aria-label="Bank Connections" class="settings-section">
      <h2 v-if="!workspace && !loading" class="sf-section-title">
        Bank Connections <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-section-icon" />
      </h2>
      <p v-if="error" class="bank-error" role="alert">{{ error }}</p>
      <p class="sf-sr-only" role="status">{{ loading ? 'Loading bank connections…' : '' }}</p>
      <WorkspaceSkeleton v-if="loading" kind="bank" aria-busy="true" />
      <RouterLink v-else-if="needsSignIn" :to="signInLocation(route)" custom v-slot="{ href, navigate }">
        <UButton label="Sign In" :to="href" class="sf-control" @click="navigate" />
      </RouterLink>
      <BankConnection v-else-if="workspace" title="Bank Connections"
        :name="providerName" :state="state" :detail="detail" :accounts="workspace.accounts"
        :busy="busy" :last-synced="lastSynced" @connect="openLink($event)" @reconnect="openLink($event, true)"
        @import="importTransactions" />
      <div v-else><UButton label="Try Again" class="sf-control" @click="loadWorkspace" /></div>
      <p v-if="notice" role="status">{{ notice }}</p>
    </section>

    <section aria-labelledby="appearance-heading">
      <UCard class="sf-panel">
        <div class="appearance-controls">
          <h2 id="appearance-heading" class="sf-section-title">
            Appearance <UIcon name="i-lucide-palette" aria-hidden="true" class="sf-section-icon" />
          </h2>
          <USelectMenu
            v-model="themePreference"
            aria-labelledby="appearance-heading"
            :items="themes"
            value-key="value"
            :search-input="false"
            :content="{ side: 'top', align: 'end' }"
            :ui="{ content: 'z-40' }"
            class="sf-control appearance-select"
          />
        </div>
      </UCard>
    </section>

    <section v-if="connection" aria-labelledby="transactions-title">
      <UCard class="sf-panel sf-sticky-panel">
        <div class="settings-section">
          <div class="sf-sticky-heading history-heading">
            <h2 id="transactions-title" class="sf-section-title">
              Transactions <UIcon name="i-lucide-receipt-text" aria-hidden="true" class="sf-section-icon" />
            </h2>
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
.settings-page { display: grid; gap: var(--sf-space-5); }
.settings-section { display: grid; gap: var(--sf-space-4); min-width: 0; }
.settings-heading, .appearance-controls, .history-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: var(--sf-space-3);
}
.appearance-select { min-width: 9rem; }
.appearance-controls { --sf-section-icon-color: var(--sf-accent-gold-text); }
.bank-count { color: var(--sf-secondary-text); font-size: var(--sf-text-sm); font-weight: 600; }
.bank-error { color: var(--sf-status-negative); }

@media (width < 40rem) {
  .settings-page { gap: var(--sf-space-4); }
}
</style>
