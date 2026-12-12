<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import { bankRequest, BankApiError } from '../bank/api'
import WorkspaceSkeleton from '../components/WorkspaceSkeleton.vue'
import { signInLocation } from '../router'
import LedgerPanel from './LedgerPanel.vue'
import type { LedgerEdit, LedgerFilter, LedgerView } from './ledger'

const view = ref<LedgerView>()
const loading = ref(true)
const needsSignIn = ref(false)
const error = ref('')
const initialLoad = new AbortController()
const route = useRoute()
const router = useRouter()

function handleSessionLoss(cause: unknown) {
  if (initialLoad.signal.aborted || !(cause instanceof BankApiError) || cause.status !== 401) return
  view.value = undefined
  error.value = ''
  needsSignIn.value = true
  void router.replace(signInLocation(route))
}

async function load(filter?: LedgerFilter, signal?: AbortSignal) {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(filter ?? {})) {
    if (value) query.set(key, value)
  }

  try {
    return await bankRequest<LedgerView>(query.size ? `ledger?${query}` : 'ledger', undefined, signal)
  } catch (cause) {
    handleSessionLoss(cause)
    throw cause
  }
}

async function initialize() {
  loading.value = true
  error.value = ''
  try {
    view.value = await load(undefined, initialLoad.signal)
    needsSignIn.value = false
  } catch (cause) {
    if (!initialLoad.signal.aborted && !needsSignIn.value) {
      error.value = cause instanceof Error ? cause.message : 'Transactions could not load.'
    }
  } finally {
    loading.value = false
  }
}

async function annotate(edit: LedgerEdit) {
  try {
    await bankRequest(edit.categoryId === undefined ? 'ledger/review' : 'ledger/annotations', edit)
  } catch (cause) {
    handleSessionLoss(cause)
    throw cause
  }
}

onMounted(initialize)
onUnmounted(() => initialLoad.abort())
</script>

<template>
  <div class="ledger-page">
    <p class="sf-sr-only" role="status">{{ loading ? 'Loading transactions…' : '' }}</p>
    <WorkspaceSkeleton v-if="loading" kind="ledger" page-heading aria-busy="true" />
    <LedgerPanel v-else-if="view" page-heading :initial-view="view" :load="load" :annotate="annotate" />
    <UCard v-else-if="!needsSignIn" class="sf-panel" :ui="{ body: 'ledger-error-content' }">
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
