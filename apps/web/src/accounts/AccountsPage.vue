<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import { useToast } from '@nuxt/ui/composables/useToast'
import { api, dataVersion, errorMessage } from '../api'
import ItemCard from '../components/ItemCard.vue'
import WorkspaceSkeleton from '../components/WorkspaceSkeleton.vue'
import { formatMoney } from '../components/formatMoney'
import { isLiability, sync, syncOnOpen, type AccountsView, type Item } from './accounts'
import { openPlaidLink } from './plaidLink'

const view = ref<AccountsView>()
const loading = ref(true)
const syncing = ref(false)
const busyItem = ref<string>()
const connecting = ref(false)
const error = ref('')
const removing = ref<Item>()
const removeOpen = ref(false)
const heading = ref<HTMLElement>()
const toast = useToast()
const lifetime = new AbortController()
let poll: number | undefined
let trigger: HTMLElement | undefined

const accounts = computed(() => view.value?.items.flatMap(item => item.accounts) ?? [])
const cashCents = computed(() => accounts.value
  .filter(account => !isLiability(account))
  .reduce((total, account) => total + (account.currentBalanceCents ?? 0), 0))
const owedCents = computed(() => accounts.value
  .filter(isLiability)
  .reduce((total, account) => total + (account.currentBalanceCents ?? 0), 0))
const importing = computed(() => view.value?.items.some(item => item.status === 'ok' && !item.historyReady) ?? false)

function show(next: AccountsView) {
  view.value = next
  window.clearTimeout(poll)
  // Initial history can take minutes. Ask the server to check again while this page is open.
  if (importing.value && !lifetime.signal.aborted)
    poll = window.setTimeout(() => void run(() => sync(false), false), 20_000)
}

async function run(action: () => Promise<AccountsView>, showSyncing = true) {
  error.value = ''
  syncing.value = showSyncing
  try {
    show(await action())
  } catch (cause) {
    if (!lifetime.signal.aborted) error.value = errorMessage(cause, 'Accounts could not load.')
  } finally {
    syncing.value = false
    loading.value = false
  }
}

async function connect(event: MouseEvent, item?: Item) {
  trigger = event.currentTarget instanceof HTMLElement ? event.currentTarget : undefined
  error.value = ''
  if (item) busyItem.value = item.id
  else connecting.value = true
  try {
    const { linkToken } = await api<{ linkToken: string }>('plaid/link-token', { body: { itemId: item?.id ?? null } })
    const result = await openPlaidLink(linkToken, lifetime.signal)
    if (!result) return
    syncing.value = true
    show(item
      ? await api<AccountsView>(`items/${item.id}/reconnected`, { body: {} })
      : await api<AccountsView>('items', { body: { publicToken: result.publicToken } }))
    dataVersion.value++
    toast.add({ title: item ? `${item.institutionName} reconnected.` : 'Bank connected.', icon: 'i-lucide-circle-check', color: 'success' })
  } catch (cause) {
    error.value = errorMessage(cause, 'The bank could not be connected.')
  } finally {
    syncing.value = false
    connecting.value = false
    busyItem.value = undefined
    await nextTick()
    trigger?.focus()
  }
}

function confirmRemove(item: Item, event: MouseEvent) {
  trigger = event.currentTarget instanceof HTMLElement ? event.currentTarget : undefined
  removing.value = item
  removeOpen.value = true
}

async function remove() {
  const item = removing.value
  if (!item) return
  busyItem.value = item.id
  try {
    show(await api<AccountsView>(`items/${item.id}`, { method: 'DELETE' }))
    dataVersion.value++
    removeOpen.value = false
    toast.add({ title: `${item.institutionName} removed.`, icon: 'i-lucide-circle-check', color: 'success' })
    heading.value?.focus()
  } catch (cause) {
    error.value = errorMessage(cause, 'The bank could not be removed.')
    removeOpen.value = false
  } finally {
    busyItem.value = undefined
  }
}

onMounted(() => run(syncOnOpen, false))
onUnmounted(() => {
  lifetime.abort()
  window.clearTimeout(poll)
})
</script>

<template>
  <div class="accounts-page">
    <div class="accounts-heading">
      <h1 ref="heading" tabindex="-1" class="sf-section-title">
        Accounts <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-section-icon" />
      </h1>
      <div class="accounts-actions">
        <UButton v-if="view?.items.length" label="Refresh" icon="i-lucide-refresh-cw" color="secondary" variant="outline"
          class="sf-control" :loading="syncing" :disabled="connecting" @click="run(() => sync(true))" />
        <UButton label="Connect a Bank" icon="i-lucide-plus" class="sf-control" :loading="connecting"
          :disabled="syncing" @click="connect($event)" />
      </div>
    </div>

    <p v-if="error" class="accounts-error" role="alert">{{ error }}</p>
    <p class="sf-sr-only" role="status">{{ loading ? 'Loading accounts…' : syncing ? 'Syncing…' : '' }}</p>
    <WorkspaceSkeleton v-if="loading" kind="accounts" aria-busy="true" />

    <template v-else-if="view">
      <UCard v-if="!view.items.length" class="sf-panel">
        <div class="accounts-empty">
          <h2 class="sf-section-title">Connect Your First Bank</h2>
          <p class="sf-muted">
            Stone Free uses Plaid to read balances and transactions. It can't move money.
            Connect each bank once; every account you choose at that bank comes with it.
          </p>
        </div>
      </UCard>

      <template v-else>
        <dl class="accounts-totals sf-number" aria-label="Totals">
          <div><dt>Cash and Savings</dt><dd>{{ formatMoney(cashCents) }}</dd></div>
          <div><dt>Credit and Loans Owed</dt><dd>{{ formatMoney(owedCents) }}</dd></div>
        </dl>
        <UCard v-for="item in view.items" :key="item.id" class="sf-panel">
          <ItemCard :item="item" :syncing="syncing" :busy="busyItem === item.id"
            @reconnect="connect($event, item)" @remove="confirmRemove(item, $event)" />
        </UCard>
      </template>
    </template>

    <UModal v-model:open="removeOpen" :title="`Remove ${removing?.institutionName ?? 'Bank'}?`"
      description="Stone Free revokes its Plaid access and deletes this bank's accounts, transactions, and your edits to them."
      :dismissible="!busyItem" @after:leave="trigger?.focus()">
      <template #footer>
        <div class="remove-actions">
          <UButton label="Cancel" variant="ghost" class="sf-control" :disabled="Boolean(busyItem)" @click="removeOpen = false" />
          <UButton label="Remove Bank" color="error" class="sf-control" :loading="Boolean(busyItem)" @click="remove" />
        </div>
      </template>
    </UModal>
  </div>
</template>

<style scoped>
.accounts-page { display: grid; gap: var(--sf-space-5); }
.accounts-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--sf-space-3);
}
.accounts-actions { display: flex; flex-wrap: wrap; gap: var(--sf-space-2); }
.accounts-error { color: var(--sf-status-negative); }
.accounts-empty { display: grid; gap: var(--sf-space-3); max-width: 38rem; }
.accounts-totals {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--sf-space-3);
  margin: 0;
}
.accounts-totals div {
  padding: var(--sf-space-4);
  border-radius: var(--sf-radius-lg);
  background: var(--sf-surface);
  box-shadow: var(--sf-shadow);
}
.accounts-totals dt { color: var(--sf-muted); font-size: var(--sf-text-sm); }
.accounts-totals dd { margin: var(--sf-space-1) 0 0; font-size: 1.5rem; font-weight: 650; }
.remove-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: var(--sf-space-2); width: 100%; }

@media (width < 32rem) {
  .accounts-actions { width: 100%; }
  .accounts-actions > * { flex: 1; justify-content: center; }
  .accounts-totals dd { font-size: 1.25rem; }
}
</style>
