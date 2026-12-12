<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import type { BankConnectionStatus } from '../bank/api'
import BudgetOverview from '../components/BudgetOverview.vue'

const props = defineProps<{ month: string; connection: BankConnectionStatus | null }>()

const content = computed(() => {
  const connection = props.connection
  if (!connection) return {
    heading: 'Connect a Bank',
    detail: 'Connect an account to bring your posted transactions into Stone Free.',
    action: 'Connect a Bank',
    destination: '/settings#bank-connections',
  }
  if (connection.state === 'reconnect') return {
    heading: 'Reconnect Your Bank',
    detail: 'Restore the connection to keep importing transactions.',
    action: 'Manage Bank Connection',
    destination: '/settings#bank-connections',
  }
  if (!connection.historyComplete) return {
    heading: 'Waiting for First Import',
    detail: connection.state === 'retrying'
      ? 'The last import attempt failed. Stone Free will try again automatically.'
      : 'Stone Free is importing your posted transaction history.',
    action: 'Check Import Status',
    destination: '/settings#bank-connections',
  }
  return {
    heading: 'Monthly Plans Are Coming',
    detail: 'Your bank history is ready. You can review and categorize your posted transactions now.',
    action: 'View Transactions',
    destination: '/transactions',
  }
})
</script>

<template>
  <BudgetOverview :title="month">
    <div class="budget-setup">
      <div class="budget-message">
        <h3>{{ content.heading }}</h3>
        <p>{{ content.detail }}</p>
      </div>
      <RouterLink :to="content.destination" custom v-slot="{ href, navigate }">
        <UButton :label="content.action" :to="href" color="neutral" variant="outline" class="sf-control budget-link"
          @click="navigate" />
      </RouterLink>
    </div>
  </BudgetOverview>
</template>

<style scoped>
.budget-setup {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--sf-space-4);
}

.budget-message { display: grid; gap: var(--sf-space-2); }
.budget-message h3 { font-size: var(--sf-text-base); line-height: 1.2; }
.budget-link { background: var(--sf-budget-action); color: var(--sf-on-budget-action); }
.budget-link:hover { background: var(--sf-budget-action-hover); }
.budget-link:focus-visible { outline-color: var(--sf-budget-text); }
</style>
