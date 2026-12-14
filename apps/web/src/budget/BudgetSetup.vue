<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import type { Item } from '../accounts/accounts'
import BudgetOverview from '../components/BudgetOverview.vue'

const props = defineProps<{ month: string; items: readonly Item[] }>()

const content = computed(() => {
  if (!props.items.length) return {
    heading: 'Connect a Bank',
    detail: 'Connect your banks and cards to bring your transactions into Stone Free.',
    action: 'Connect a Bank',
    destination: '/accounts',
  }
  if (props.items.some(item => item.status === 'login_required')) return {
    heading: 'Reconnect a Bank',
    detail: 'A bank needs you to sign in again before Stone Free can import new transactions.',
    action: 'Open Accounts',
    destination: '/accounts',
  }
  if (props.items.some(item => !item.historyReady)) return {
    heading: 'Importing Your History',
    detail: 'Your bank is still preparing past transactions. This can take a few minutes.',
    action: 'Check Accounts',
    destination: '/accounts',
  }
  return {
    heading: 'Monthly Plans Are Next',
    detail: 'Your transactions are in. Review their categories while budgets are being built.',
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
