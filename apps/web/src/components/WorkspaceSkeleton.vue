<script setup lang="ts">
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import USkeleton from '@nuxt/ui/components/Skeleton.vue'

defineProps<{ kind: 'ledger' | 'bank'; pageHeading?: boolean }>()
</script>

<template>
  <UCard class="sf-panel">
    <div class="placeholder-heading" :class="{ 'bank-heading': kind === 'bank' }">
      <component :is="pageHeading ? 'h1' : 'h2'" class="sf-section-title"
        :class="{ 'sf-section-title-compact': kind === 'ledger' }">
        {{ kind === 'ledger' ? 'Transactions' : 'Bank Connections' }}
        <UIcon :name="kind === 'ledger' ? 'i-lucide-receipt-text' : 'i-lucide-landmark'"
          aria-hidden="true" class="sf-section-icon" />
      </component>
      <USkeleton v-if="kind === 'ledger'" aria-hidden="true" class="placeholder h-3 w-20" />
      <USkeleton v-else aria-hidden="true" class="placeholder bank-action" />
    </div>

    <div v-if="kind === 'ledger'" aria-hidden="true" class="placeholder-content">
      <div class="placeholder-toolbar">
        <USkeleton class="placeholder placeholder-control" />
        <USkeleton class="placeholder placeholder-square" />
        <USkeleton class="placeholder placeholder-square" />
      </div>
      <div class="placeholder-rows">
        <div v-for="row in 3" :key="row" class="placeholder-row">
          <div class="placeholder-description">
            <USkeleton class="placeholder h-4 w-full max-w-40" />
            <USkeleton class="placeholder h-3 w-full max-w-24" />
          </div>
          <USkeleton class="placeholder h-4 w-16" />
        </div>
      </div>
    </div>
    <div v-else aria-hidden="true" class="placeholder-content">
      <div class="placeholder-description">
        <USkeleton class="placeholder h-4 w-full max-w-40" />
        <USkeleton class="placeholder h-3 w-full max-w-64" />
      </div>
    </div>
  </UCard>
</template>

<style scoped>
.placeholder { background: var(--sf-highlight); }

.placeholder-heading, .placeholder-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--sf-space-3);
}

.placeholder-content {
  display: grid;
  gap: var(--sf-space-4);
  margin-top: var(--sf-space-4);
}

.placeholder-toolbar {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto auto;
  gap: var(--sf-space-2);
}

.placeholder-control, .placeholder-square, .bank-action { height: var(--sf-control-height); }
.placeholder-square { width: var(--sf-control-height); }
.bank-action { width: 10rem; }

.placeholder-description {
  display: grid;
  gap: var(--sf-space-2);
  width: min(60%, 20rem);
}

.placeholder-row {
  padding-block: var(--sf-space-4);
  border-top: 1px solid var(--sf-line);
}

@media (width < 32rem) {
  .placeholder-heading.bank-heading { display: grid; }
  .bank-action { width: 100%; }
}

@media (prefers-reduced-motion: reduce) {
  .placeholder { animation: none; }
}
</style>
