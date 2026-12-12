<script setup lang="ts">
import UBadge from '@nuxt/ui/components/Badge.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'

const statuses = {
  unlinked: { label: 'Ready to Connect', icon: 'i-lucide-link', color: 'neutral', tone: 'neutral' },
  synced: { label: 'Synced', icon: 'i-lucide-circle-check', color: 'success', tone: 'positive' },
  syncing: { label: 'Syncing', icon: 'i-lucide-refresh-cw', color: 'info', tone: 'info' },
  queued: { label: 'Queued', icon: 'i-lucide-clock', color: 'info', tone: 'info' },
  retrying: { label: 'Retrying', icon: 'i-lucide-timer-reset', color: 'warning', tone: 'warning' },
  stale: { label: 'Sync Overdue', icon: 'i-lucide-clock-alert', color: 'warning', tone: 'warning' },
  reconnect: { label: 'Reconnect Needed', icon: 'i-lucide-circle-alert', color: 'warning', tone: 'warning' },
} as const

defineProps<{ name: string; state: keyof typeof statuses; detail: string; lastSynced?: string }>()
</script>

<template>
  <div class="connection">
    <span class="connection-icon" aria-hidden="true"><UIcon name="i-lucide-landmark" class="size-4" /></span>
    <div class="connection-copy">
      <p class="connection-name">{{ name }}</p>
      <p class="sf-muted connection-detail">{{ detail }}</p>
      <p v-if="lastSynced" class="sf-muted connection-detail">{{ lastSynced }}</p>
      <UBadge
        :label="statuses[state].label"
        :icon="statuses[state].icon"
        :color="statuses[state].color"
        :class="`connection-status ${statuses[state].tone}`"
        variant="soft"
        size="sm"
      />
    </div>
  </div>
</template>

<style scoped>
.connection { display: grid; grid-template-columns: auto 1fr; gap: var(--sf-space-3); }

.connection-icon {
  display: grid;
  place-items: center;
  width: 2.5rem;
  height: 2.5rem;
  border-radius: var(--sf-radius-md);
  background: var(--sf-accent-orange-bg);
  color: var(--sf-accent-orange-text);
}

.connection-copy { min-width: 0; overflow-wrap: anywhere; }
.connection-name { font-size: var(--sf-text-sm); font-weight: 650; }
.connection-detail { margin-top: var(--sf-space-1); font-size: var(--sf-text-xs); }
.connection-status { margin-top: var(--sf-space-2); border-radius: var(--sf-radius-pill); font-size: var(--sf-text-xs); }
.neutral { background: var(--sf-hover); color: var(--sf-muted); }
.positive { background: var(--sf-status-positive-bg); color: var(--sf-status-positive); }
.info { background: var(--sf-status-info-bg); color: var(--sf-status-info); }
.warning { background: var(--sf-status-warning-bg); color: var(--sf-status-warning); }
</style>
