<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import { syncOnOpen } from '../accounts/accounts'
import { api, dataVersion, errorMessage } from '../api'
import WorkspaceSkeleton from '../components/WorkspaceSkeleton.vue'
import LedgerPanel from './LedgerPanel.vue'
import type { LedgerEdit, LedgerFilter, LedgerView } from './ledger'

const view = ref<LedgerView>()
const panel = ref<InstanceType<typeof LedgerPanel>>()
const loading = ref(true)
const error = ref('')
const lifetime = new AbortController()

function load(filter?: LedgerFilter, signal?: AbortSignal) {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(filter ?? {})) {
    if (value) query.set(key, value)
  }
  return api<LedgerView>(query.size ? `transactions?${query}` : 'transactions', { signal })
}

function annotate({ id, ...edit }: LedgerEdit) {
  return api<void>(`transactions/${id}`, { method: 'PUT', body: edit })
}

async function initialize() {
  loading.value = true
  error.value = ''
  try {
    view.value = await load(undefined, lifetime.signal)
  } catch (cause) {
    if (!lifetime.signal.aborted) error.value = errorMessage(cause, 'Transactions could not load.')
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  await initialize()
  // Show stored transactions right away, then pick up anything the open-app sync brings in.
  syncOnOpen().catch(() => {})
})
watch(dataVersion, () => void panel.value?.refresh())
onUnmounted(() => lifetime.abort())
</script>

<template>
  <div class="ledger-page">
    <p class="sf-sr-only" role="status">{{ loading ? 'Loading transactions…' : '' }}</p>
    <WorkspaceSkeleton v-if="loading" kind="ledger" page-heading aria-busy="true" />
    <LedgerPanel v-else-if="view" ref="panel" page-heading :initial-view="view" :load="load" :annotate="annotate" />
    <UCard v-else class="sf-panel" :ui="{ body: 'ledger-error-content' }">
      <h1 class="sf-section-title sf-section-title-compact">
        Transactions <UIcon name="i-lucide-receipt-text" aria-hidden="true" class="sf-section-icon" />
      </h1>
      <p v-if="error" role="alert" class="ledger-error">{{ error }}</p>
      <div><UButton label="Try Again" class="sf-control" @click="initialize" /></div>
    </UCard>
  </div>
</template>

<style scoped>
.ledger-page :deep(.ledger-error-content) { display: grid; gap: var(--sf-space-4); }
.ledger-error { color: var(--sf-status-negative); }
</style>
