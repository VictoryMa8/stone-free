<script setup lang="ts">
import { computed, useId } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import type { BudgetCategory } from './budget'
import { formatMoney } from './formatMoney'

const props = defineProps<{ title: string; categories: readonly BudgetCategory[] }>()
const emit = defineEmits<{ selectCategory: [id: string] }>()

const headingId = useId()
const planned = computed(() => props.categories.reduce((total, category) => total + category.plannedCents, 0))
const spent = computed(() => props.categories.reduce((total, category) => total + category.spentCents, 0))
const remaining = computed(() => planned.value - spent.value)
const scale = computed(() => Math.max(1, ...props.categories.map(
  ({ plannedCents, spentCents }) => Math.max(plannedCents, spentCents),
)))

function barWidth(cents: number) {
  return `${Math.max(0, cents) / scale.value * 100}%`
}

function differenceLabel(cents: number) {
  return `${formatMoney(Math.abs(cents))} ${cents < 0 ? 'over' : 'left'}`
}
</script>

<template>
  <section :aria-labelledby="headingId">
    <UCard class="sf-panel">
      <div class="budget-header">
        <div>
          <h2 :id="headingId">{{ title }}</h2>
          <p class="budget-total sf-number">
            <strong>{{ formatMoney(spent) }}</strong>
            <span>spent of {{ formatMoney(planned) }} planned</span>
          </p>
        </div>
        <slot name="actions" />
      </div>

      <div class="budget-breakdown">
        <p class="budget-balance sf-number" :class="{ 'is-over': remaining < 0 }">
          {{ differenceLabel(remaining) }} overall
        </p>
        <div class="chart-key" aria-hidden="true">
          <span><i class="planned-key"></i>Planned</span>
          <span><i class="spent-key"></i>Spent</span>
        </div>
      </div>

      <ul class="category-list">
        <li
          v-for="category in categories"
          :key="category.id"
          class="category-row"
          :style="{ '--category-color': `var(--sf-category-${category.color})` }"
        >
          <UButton
            variant="ghost"
            color="neutral"
            class="category-button sf-control"
            :aria-label="`View ${category.label} transactions`"
            @click="emit('selectCategory', category.id)"
          >
            <i class="category-dot" aria-hidden="true"></i>
            <span>{{ category.label }}</span>
            <UIcon name="i-lucide-chevron-right" class="category-chevron" aria-hidden="true" />
          </UButton>
          <div class="category-bars" aria-hidden="true">
            <div class="plan-bar" :style="{ width: barWidth(category.plannedCents) }"></div>
            <div class="spent-bar" :style="{ width: barWidth(category.spentCents) }"></div>
          </div>
          <p class="category-amounts sf-number">
            <strong>{{ formatMoney(category.spentCents) }}</strong>
            <span class="sf-sr-only">spent</span>
            <span class="category-plan">
              <span aria-hidden="true"> / </span>{{ formatMoney(category.plannedCents) }} <span class="sf-sr-only">planned</span>
            </span>
          </p>
          <p class="category-balance sf-number" :class="{ 'is-over': category.spentCents > category.plannedCents }">
            {{ differenceLabel(category.plannedCents - category.spentCents) }}
          </p>
        </li>
      </ul>
    </UCard>
  </section>
</template>

<style scoped>
.budget-header, .budget-breakdown, .chart-key, .chart-key span {
  display: flex;
  align-items: center;
}

.budget-header, .budget-breakdown {
  justify-content: space-between;
  gap: var(--sf-space-3);
}

.budget-header { align-items: flex-start; }

.budget-total {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: var(--sf-space-1) var(--sf-space-2);
  margin-top: var(--sf-space-4);
  color: var(--sf-muted);
  font-size: var(--sf-text-sm);
}

.budget-total strong {
  color: var(--sf-text);
  font-size: clamp(1.9rem, 4vw, 2.8rem);
  font-weight: 650;
  letter-spacing: -0.045em;
  line-height: 1.05;
}

.budget-breakdown {
  flex-wrap: wrap;
  margin-top: var(--sf-space-4);
  padding-bottom: var(--sf-space-3);
  border-bottom: 1px solid var(--sf-line);
}

.budget-balance, .category-balance {
  color: var(--sf-muted);
  font-size: var(--sf-text-xs);
  font-weight: 600;
}

.is-over { color: var(--sf-status-negative); }

.chart-key {
  flex-wrap: wrap;
  gap: var(--sf-space-3);
  color: var(--sf-muted);
  font-size: var(--sf-text-xs);
}

.chart-key span { gap: var(--sf-space-1); }

.chart-key i {
  width: var(--sf-space-3);
  height: var(--sf-space-1);
  border-radius: var(--sf-radius-pill);
}

.planned-key, .plan-bar { background: var(--sf-plan-bar); }
.spent-key { background: var(--sf-primary); }

.category-list { margin: 0; padding: 0; list-style: none; }

.category-row {
  display: grid;
  grid-template-columns: minmax(6.5rem, 0.8fr) minmax(0, 1.8fr) 6.5rem 4.25rem;
  align-items: center;
  gap: var(--sf-space-3);
  min-height: 3.5rem;
  border-bottom: 1px solid var(--sf-line);
}

.category-row:last-child { border-bottom: 0; }

.category-button {
  justify-content: flex-start;
  gap: var(--sf-space-2);
  width: fit-content;
  max-width: 100%;
  padding-inline: var(--sf-space-1);
  color: var(--sf-text);
  font-size: var(--sf-text-sm);
  font-weight: 600;
  overflow-wrap: anywhere;
  text-align: left;
}

.category-button .category-chevron { color: var(--sf-muted); width: 0.625rem; height: 0.625rem; }

.category-dot {
  flex: 0 0 var(--sf-space-2);
  height: var(--sf-space-2);
  border-radius: var(--sf-radius-pill);
  background: var(--category-color);
}

.category-bars { display: grid; gap: var(--sf-space-1); }

.category-bars div { height: var(--sf-space-1); border-radius: var(--sf-radius-pill); }
.category-bars .spent-bar { height: var(--sf-space-2); background: var(--category-color); }

.category-amounts { font-size: var(--sf-text-sm); text-align: right; overflow-wrap: anywhere; }
.category-plan { color: var(--sf-muted); font-size: var(--sf-text-xs); }
.category-balance { text-align: right; }

@media (max-width: 37.5rem) {
  .budget-header h2 { font-size: clamp(1.65rem, 6.5vw, 1.85rem); }

  .category-row {
    grid-template-columns: minmax(0, 1fr) 6.5rem;
    gap: var(--sf-space-1) var(--sf-space-3);
    padding-bottom: var(--sf-space-3);
  }

  .category-bars { grid-row: 2; }
  .category-balance { grid-column: 2; }
}
</style>
