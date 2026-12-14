<script setup lang="ts">
import { computed } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import {
  accountIcon, accountKind, isLiability, itemDetail, itemState, lastSyncedLabel, type Item,
} from '../accounts/accounts'
import ConnectionStatus from './ConnectionStatus.vue'
import { formatMoney } from './formatMoney'

const props = defineProps<{ item: Item; syncing?: boolean; busy?: boolean }>()
defineEmits<{ reconnect: [event: MouseEvent]; remove: [event: MouseEvent] }>()

const state = computed(() => itemState(props.item, props.syncing ?? false))
</script>

<template>
  <article class="item-card" :aria-label="item.institutionName">
    <div class="item-heading">
      <div role="status">
        <ConnectionStatus :name="item.institutionName" :state="state" :detail="itemDetail(item)"
          :last-synced="lastSyncedLabel(item)" />
      </div>
      <div class="item-actions">
        <UButton v-if="item.status === 'login_required'" label="Reconnect" icon="i-lucide-link"
          class="sf-control" :loading="busy" @click="$emit('reconnect', $event)" />
        <UButton label="Remove" icon="i-lucide-unlink" color="neutral" variant="ghost"
          :aria-label="`Remove ${item.institutionName}`" class="sf-control" :disabled="busy"
          @click="$emit('remove', $event)" />
      </div>
    </div>
    <ul v-if="item.accounts.length" class="account-list" :aria-label="`${item.institutionName} accounts`">
      <li v-for="account in item.accounts" :key="account.id">
        <UIcon :name="accountIcon(accountKind(account))" aria-hidden="true" class="account-icon" />
        <div class="account-summary">
          <p class="account-name">{{ account.name }}</p>
          <p class="sf-muted account-detail">
            <span class="capitalize">{{ accountKind(account) }}</span><span v-if="account.mask"> · ••{{ account.mask }}</span>
            · {{ account.transactionCount }} {{ account.transactionCount === 1 ? "transaction" : "transactions" }}
          </p>
        </div>
        <p v-if="account.currentBalanceCents !== null" class="account-balance sf-number"
          :class="{ 'is-owed': isLiability(account) }">
          {{ formatMoney(account.currentBalanceCents) }}
          <span v-if="isLiability(account)" class="sf-muted account-detail">owed</span>
        </p>
      </li>
    </ul>
  </article>
</template>

<style scoped>
.item-card { display: grid; gap: var(--sf-space-4); min-width: 0; }
.item-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--sf-space-3);
}
.item-actions { display: flex; flex-wrap: wrap; gap: var(--sf-space-2); }
.account-list { margin: 0; padding: 0; list-style: none; }
.account-list li {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: var(--sf-space-3);
  padding-block: var(--sf-space-3);
  border-top: 1px solid var(--sf-line);
}
.account-list li:last-child { padding-bottom: 0; }
.account-icon { width: 1.25rem; height: 1.25rem; color: var(--sf-secondary-text); }
.account-summary { min-width: 0; }
.account-name { font-weight: 650; overflow-wrap: anywhere; }
.account-detail { font-size: var(--sf-text-sm); overflow-wrap: anywhere; }
.account-balance { font-weight: 650; text-align: right; white-space: nowrap; }
.account-balance .account-detail { display: block; font-weight: 500; }

@media (width < 32rem) {
  .item-actions { width: 100%; }
  .item-actions > * { flex: 1; justify-content: center; }
}
</style>
