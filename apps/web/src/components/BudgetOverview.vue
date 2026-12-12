<script setup lang="ts">
import { computed, useId } from 'vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import type { BudgetCategory } from './budget'
import { formatMoney } from './formatMoney'

const props = defineProps<{ title: string; categories?: readonly BudgetCategory[] }>()

const headingId = useId()
const planned = computed(() => props.categories?.reduce((total, category) => total + category.plannedCents, 0) ?? 0)
const spent = computed(() => props.categories?.reduce((total, category) => total + category.spentCents, 0) ?? 0)
const remaining = computed(() => planned.value - spent.value)
const progress = computed(() => planned.value > 0
  ? Math.min(100, Math.max(0, spent.value / planned.value * 100))
  : 0)
</script>

<template>
  <section :aria-labelledby="headingId">
    <UCard class="budget-overview">
      <h2 :id="headingId" class="sf-section-title">
        {{ title }} <UIcon name="i-lucide-wallet" aria-hidden="true" class="sf-section-icon" />
      </h2>
      <div v-if="categories" class="overview-layout">
        <div>
          <p class="overview-balance sf-number" :class="{ 'is-over': remaining < 0 }">
            <strong>{{ formatMoney(Math.abs(remaining)) }}</strong>
            <span>{{ remaining < 0 ? 'Over Budget' : 'Left' }}</span>
          </p>
          <p class="overview-figures sf-number">
            <span>{{ formatMoney(spent) }} Spent</span>
            <span>{{ formatMoney(planned) }} Planned</span>
          </p>
          <div v-if="planned > 0" class="overview-track" aria-hidden="true">
            <div class="overview-progress" :style="{ width: `${progress}%` }"></div>
          </div>
        </div>
        <div v-if="$slots.actions" class="overview-actions">
          <slot name="actions" />
        </div>
      </div>
      <div v-else class="overview-content">
        <slot />
      </div>
    </UCard>
  </section>
</template>

<style scoped>
.budget-overview {
  --sf-section-icon-color: var(--sf-budget-text);
  background: var(--sf-budget-base);
  background-image: var(--sf-budget-gradient);
  color: var(--sf-budget-text);
}

.overview-layout {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--sf-space-4);
}

.overview-layout > :first-child { min-width: 0; }
.overview-actions { margin-inline-start: auto; }
.overview-content { margin-top: var(--sf-space-4); }

.overview-balance {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: var(--sf-space-1) var(--sf-space-2);
  margin-top: var(--sf-space-2);
  font-weight: 550;
  overflow-wrap: anywhere;
}

.overview-balance strong {
  font-size: clamp(2rem, 6vw, 3.5rem);
  font-weight: 650;
  letter-spacing: -0.05em;
  line-height: 1.05;
}

.overview-figures {
  display: flex;
  flex-wrap: wrap;
  gap: var(--sf-space-1) var(--sf-space-4);
  margin-top: var(--sf-space-2);
  font-size: var(--sf-text-sm);
}

.overview-track,
.overview-progress {
  height: var(--sf-space-1);
  border-radius: var(--sf-radius-pill);
}

.overview-track { background: var(--sf-budget-track); margin-top: var(--sf-space-4); }
.overview-progress { background: var(--sf-budget-progress); }
.is-over { color: var(--sf-budget-over); }
.is-over ~ .overview-track .overview-progress { background: var(--sf-budget-over); }
</style>
