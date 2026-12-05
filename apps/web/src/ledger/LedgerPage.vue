<script setup lang="ts">
import { nextTick, onMounted, ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import OwnerSignIn from '../bank/OwnerSignIn.vue'
import { bankRequest, BankApiError } from '../bank/api'
import LedgerPanel from './LedgerPanel.vue'
import type { LedgerEdit, LedgerFilter, LedgerView } from './ledger'

const view = ref<LedgerView>()
const loading = ref(true)
const signingOut = ref(false)
const needsSignIn = ref(false)
const error = ref('')
const heading = ref<HTMLElement>()

function handleSessionLoss(cause: unknown) {
  if (cause instanceof BankApiError && cause.status === 401) void showSignIn()
}

async function showSignIn() {
  view.value = undefined
  error.value = ''
  needsSignIn.value = true
  await nextTick()
  heading.value?.focus()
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
    view.value = await load()
    needsSignIn.value = false
  } catch (cause) {
    if (!needsSignIn.value) error.value = cause instanceof Error ? cause.message : 'The ledger could not load.'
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

async function signOut() {
  signingOut.value = true
  try {
    await bankRequest('sign-out', {})
    await showSignIn()
  } catch (cause) {
    handleSessionLoss(cause)
    if (!needsSignIn.value) error.value = cause instanceof Error ? cause.message : 'Sign-out failed.'
  } finally {
    signingOut.value = false
  }
}

onMounted(initialize)
</script>

<template>
  <div class="ledger-page">
    <h1 ref="heading" class="sf-page-title" tabindex="-1">
      Ledger <UIcon name="i-lucide-book-open" aria-hidden="true" class="sf-page-heading-icon" />
    </h1>
    <Teleport to="#page-header-actions">
      <UButton v-if="view" label="Sign Out" color="secondary" variant="outline" class="sf-control" :loading="signingOut" @click="signOut" />
    </Teleport>
    <p v-if="error" role="alert" class="ledger-error">{{ error }}</p>
    <p v-if="loading" role="status">Opening the owner workspace…</p>
    <OwnerSignIn v-else-if="needsSignIn" @signed-in="initialize" />
    <LedgerPanel v-else-if="view" :initial-view="view" :load="load" :annotate="annotate" />
    <div v-else><UButton label="Try Again" class="sf-control" @click="initialize" /></div>
  </div>
</template>

<style scoped>
.ledger-page { display: grid; gap: var(--sf-space-8); padding-block: var(--sf-space-8); }
.ledger-error { color: var(--sf-status-negative); }

@media (width < 40rem) {
  .ledger-page { gap: var(--sf-space-6); padding-block: var(--sf-space-5); }
}
</style>
