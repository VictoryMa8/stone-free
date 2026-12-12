<script setup lang="ts">
import { RouterLink } from 'vue-router';
import UButton from '@nuxt/ui/components/Button.vue';
import UIcon from '@nuxt/ui/components/Icon.vue';
import BudgetOverview from '../components/BudgetOverview.vue';
import StoneFreeMark from '../components/StoneFreeMark.vue';
import { sampleCategories, sampleTransactions } from '../gallery/sampleData';

const exampleBudget = sampleCategories.map((category) => ({
  ...category,
  spentCents: sampleTransactions
    .filter((transaction) => transaction.categoryId === category.id)
    .reduce((total, transaction) => total + transaction.amountCents, 0),
}));
</script>

<template>
  <div class="welcome-page">
    <div class="welcome-banner">
      <div class="welcome-art" aria-hidden="true">
        <StoneFreeMark class="welcome-watermark" />
      </div>
      <div class="welcome-brand">
        <StoneFreeMark class="welcome-mark" />
        <span>Stone Free</span>
      </div>

      <div class="welcome-hero">
        <div class="welcome-intro">
          <h1>
            <span class="welcome-promise">No ads, no subscriptions.</span>
            <span>Budget privately for free.</span>
          </h1>
          <p class="welcome-description">
            Manage your spending your way. None of your data sent to large
            corporations.
          </p>
          <div>
            <RouterLink to="/budget" custom v-slot="{ href, navigate }">
              <UButton
                label="Open Stone Free"
                :to="href"
                trailing-icon="i-lucide-arrow-right"
                class="sf-control"
                size="lg"
                @click="navigate"
              />
            </RouterLink>
          </div>
        </div>

        <BudgetOverview
          title="Monthly Budget Preview"
          :categories="exampleBudget"
        />
      </div>
    </div>

    <ul class="welcome-details" role="list">
      <li>
        <span class="detail-mark detail-bank"
          ><UIcon name="i-lucide-landmark" aria-hidden="true" class="size-5"
        /></span>
        <div>
          <h2>Bank Connections</h2>
          <p>Import posted transactions from a connected U.S. bank account.</p>
        </div>
      </li>
      <li>
        <span class="detail-mark detail-transactions"
          ><UIcon
            name="i-lucide-receipt-text"
            aria-hidden="true"
            class="size-5"
        /></span>
        <div>
          <h2>Transaction Review</h2>
          <p>
            Search purchases and deposits, update categories, and mark
            transactions as reviewed.
          </p>
        </div>
      </li>
      <li>
        <span class="detail-mark"
          ><UIcon name="i-lucide-wallet" aria-hidden="true" class="size-5"
        /></span>
        <div>
          <h2>Monthly Budgets</h2>
          <p>
            Coming next. Compare what you planned to spend with what you spent.
          </p>
        </div>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.welcome-banner {
  position: relative;
  isolation: isolate;
}

.welcome-art {
  position: absolute;
  inset: 0;
  z-index: -1;
  overflow: clip;
  pointer-events: none;
  background: radial-gradient(
    ellipse at 76% 38%,
    color-mix(in srgb, var(--sf-brand-orange) 13%, transparent),
    transparent 62%
  );
  mask-image:
    linear-gradient(to right, transparent, #000 10%, #000 86%, transparent),
    linear-gradient(to bottom, transparent, #000 12%, #000 78%, transparent);
  mask-composite: intersect;
}

.welcome-brand {
  display: flex;
  align-items: center;
  gap: clamp(var(--sf-space-3), 2vw, var(--sf-space-5));
  font: 700 clamp(2.5rem, 8vw, 5.25rem)/1 var(--sf-font-display);
  letter-spacing: -0.04em;
}

.welcome-mark {
  flex: none;
  width: 1em;
  height: 1em;
}

.welcome-watermark {
  position: absolute;
  inset-block-start: calc(-1 * var(--sf-space-4));
  inset-inline-end: var(--sf-space-6);
  width: clamp(20rem, 54vw, 41rem);
  height: auto;
  opacity: 0.18;
}

.welcome-hero {
  display: grid;
  align-items: center;
  grid-template-columns: minmax(0, 1.1fr) minmax(0, 0.9fr);
  gap: clamp(var(--sf-space-6), 6vw, var(--sf-space-16));
  padding-block: clamp(var(--sf-space-6), 5vw, var(--sf-space-16))
    clamp(var(--sf-space-8), 8vw, 6rem);
}

.welcome-intro {
  display: grid;
  gap: var(--sf-space-4);
}
.welcome-intro h1 {
  display: grid;
  gap: var(--sf-space-4);
  max-width: 13ch;
  font-size: clamp(2.375rem, 6vw, 4.75rem);
  text-wrap: balance;
}
.welcome-promise {
  color: var(--sf-accent-orange-text);
}
:global([data-theme='dark'] .welcome-promise) {
  color: var(--sf-brand-orange);
}
.welcome-description {
  max-width: 39ch;
  color: var(--sf-muted);
}

.welcome-details {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--sf-space-6);
  border-block-start: 1px solid var(--sf-line);
  border-image: var(--sf-accent-rule) 1;
  padding-block-start: var(--sf-space-6);
}

.welcome-details li {
  display: flex;
  align-items: flex-start;
  gap: var(--sf-space-3);
}
.welcome-details h2 {
  margin-block-end: var(--sf-space-1);
  font-size: 1.25rem;
}
.welcome-details p {
  color: var(--sf-muted);
  font-size: var(--sf-text-sm);
}
.detail-mark {
  display: grid;
  flex: none;
  place-items: center;
  width: var(--sf-space-10);
  height: var(--sf-space-10);
  border-radius: var(--sf-radius-md);
  background: var(--sf-accent-gold-bg);
  color: var(--sf-accent-gold-text);
}
.detail-bank {
  background: var(--sf-secondary-soft);
  color: var(--sf-secondary-text);
}
.detail-transactions {
  background: var(--sf-accent-orange-bg);
  color: var(--sf-accent-orange-text);
}

@media (width < 48rem) {
  .welcome-watermark {
    inset-block-start: 0;
    inset-inline-end: -5rem;
  }
  .welcome-hero,
  .welcome-details {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
