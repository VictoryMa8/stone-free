<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import USkeleton from '@nuxt/ui/components/Skeleton.vue'
import { bankRequest, BankApiError, type BankConnectionStatus } from '../bank/api'
import BudgetOverview from '../components/BudgetOverview.vue'
import { signInLocation } from '../router'
import BudgetSetup from './BudgetSetup.vue'

const route = useRoute()
const router = useRouter()
const month = new Intl.DateTimeFormat('en-US', { month: 'long', year: 'numeric' }).format(new Date())
const lifetime = new AbortController()
const workspace = ref<{ connection: BankConnectionStatus | null }>()
const loading = ref(true)
const error = ref('')

async function load() {
  loading.value = true
  error.value = ''
  try {
    workspace.value = await bankRequest('bank/status', undefined, lifetime.signal)
  } catch (cause) {
    if (lifetime.signal.aborted) return
    if (cause instanceof BankApiError && cause.status === 401) {
      await router.replace(signInLocation(route))
    } else {
      error.value = cause instanceof Error ? cause.message : 'Budget could not load.'
    }
  } finally {
    loading.value = false
  }
}

onMounted(load)
onUnmounted(() => lifetime.abort())
</script>

<template>
  <div>
    <h1 class="sf-sr-only">Budget</h1>
    <BudgetOverview v-if="loading" :title="month" aria-busy="true">
      <p class="sf-sr-only" role="status">Loading budget…</p>
      <USkeleton class="h-5 w-36 max-w-full bg-(--sf-budget-track)" aria-hidden="true" />
    </BudgetOverview>
    <BudgetSetup v-else-if="workspace" :month="month" :connection="workspace.connection" />
    <BudgetOverview v-else-if="error" :title="month">
      <div class="budget-error">
        <p role="alert">{{ error }}</p>
        <div><UButton label="Try Again" color="neutral" class="sf-control" @click="load" /></div>
      </div>
    </BudgetOverview>
  </div>
</template>

<style scoped>
.budget-error { display: grid; gap: var(--sf-space-3); }
</style>
