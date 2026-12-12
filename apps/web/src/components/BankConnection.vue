<script setup lang="ts">
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import ConnectionStatus from './ConnectionStatus.vue'
import type { AccountCoverage, SyncState } from '../bank/api'

withDefaults(defineProps<{
  title?: string
  name: string
  state: 'unlinked' | SyncState
  detail: string
  lastSynced?: string
  accounts: readonly AccountCoverage[]
  busy?: boolean
}>(), { title: 'Bank Connection' })
defineEmits<{ connect: [event: MouseEvent]; reconnect: [event: MouseEvent]; import: [] }>()

const dateFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeZone: 'UTC' })
</script>

<template>
  <UCard class="sf-panel sf-sticky-panel">
    <div class="bank-heading sf-sticky-heading">
      <h2 class="sf-section-title">
        {{ title }} <UIcon name="i-lucide-landmark" aria-hidden="true" class="sf-section-icon" />
      </h2>
      <slot name="action">
        <UButton v-if="state === 'unlinked'" label="Connect a Bank" icon="i-lucide-landmark"
          class="sf-control bank-action" :loading="busy" @click="$emit('connect', $event)" />
        <UButton v-else-if="state === 'reconnect'" label="Reconnect Bank" icon="i-lucide-link"
          class="sf-control bank-action" :loading="busy" @click="$emit('reconnect', $event)" />
        <UButton v-else label="Import Transactions" icon="i-lucide-refresh-cw" color="secondary" variant="outline"
          class="sf-control bank-action" :loading="busy" @click="$emit('import')" />
      </slot>
    </div>
    <div role="status" class="bank-status">
      <ConnectionStatus :name="name" :state="state" :detail="detail" :last-synced="lastSynced" />
    </div>
    <ul v-if="accounts.length" class="account-list" aria-label="Linked accounts">
      <li v-for="account in accounts" :key="account.id">
        <div class="account-summary">
          <p class="account-name">{{ account.name }}</p>
          <p class="sf-muted account-detail">
            {{ account.type }}<span v-if="account.mask"> · ending in {{ account.mask }}</span>
          </p>
        </div>
        <div class="account-history">
          <p class="sf-number">{{ account.postedCount }} posted</p>
          <p v-if="account.firstPostedOn && account.lastPostedOn" class="sf-muted account-detail">
            {{ dateFormat.formatRange(new Date(account.firstPostedOn), new Date(account.lastPostedOn)) }}
          </p>
        </div>
      </li>
    </ul>
  </UCard>
</template>

<style scoped>
.bank-heading { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--sf-space-3); }
.bank-status { margin-top: var(--sf-space-4); }
.account-list { margin: var(--sf-space-5) 0 0; padding: 0; list-style: none; }
.account-list li {
  border-top: 1px solid var(--sf-line);
  padding-block: var(--sf-space-3);
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: start;
  gap: var(--sf-space-2) var(--sf-space-4);
}
.account-list li:last-child { padding-bottom: 0; }
.account-summary { min-width: 0; }
.account-name { font-weight: 650; overflow-wrap: anywhere; }
.account-detail { font-size: var(--sf-text-sm); overflow-wrap: anywhere; }
.account-history { font-size: var(--sf-text-sm); text-align: right; }

@media (width < 32rem) {
  .bank-heading { display: grid; gap: var(--sf-space-3); }
  .bank-heading :deep(.bank-action) { width: 100%; justify-content: center; }
  .account-list li { grid-template-columns: minmax(0, 1fr); }
  .account-history { text-align: left; }
}
</style>
