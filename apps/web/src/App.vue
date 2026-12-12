<script setup lang="ts">
import { ref, watch } from 'vue'
import { RouterLink, RouterView, useRoute } from 'vue-router'
import UApp from '@nuxt/ui/components/App.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import { pageRoutes } from './router'

const route = useRoute()
const main = ref<HTMLElement>()

watch(() => route.name, (_, previous) => {
  if (previous) main.value?.focus({ preventScroll: true })
}, { flush: 'post' })
</script>

<template>
  <UApp :toaster="{ duration: 3000, progress: false, position: 'bottom-right', ui: { viewport: 'bottom-20' } }">
    <a class="skip-link" href="#main-content">Skip to content</a>
    <main id="main-content" ref="main" class="shell page-content" :class="{ 'welcome-content': route.name === 'welcome' }"
      tabindex="-1">
      <RouterView />
    </main>
    <nav v-if="route.name !== 'welcome'" class="bottom-nav" aria-label="Stone Free">
      <div class="bottom-nav-inner shell">
        <RouterLink v-for="item in pageRoutes" :key="item.name" :to="item.path"
          class="bottom-nav-link" :data-page="item.name" exact-active-class="is-active">
          <UIcon :name="item.meta.icon" aria-hidden="true" class="size-4 shrink-0 bottom-nav-icon" />
          <span>{{ item.meta.title }}</span>
        </RouterLink>
      </div>
    </nav>
  </UApp>
</template>

<style scoped>
.shell {
  width: min(100%, var(--sf-content-width));
  margin-inline: auto;
  padding-inline-start: max(var(--sf-gutter), env(safe-area-inset-left));
  padding-inline-end: max(var(--sf-gutter), env(safe-area-inset-right));
}

.skip-link {
  position: absolute;
  inset-block-start: calc(var(--sf-space-2) + env(safe-area-inset-top));
  inset-inline-start: max(var(--sf-space-2), env(safe-area-inset-left));
  z-index: 1;
  transform: translateY(-150%);
  padding: var(--sf-space-2) var(--sf-space-3);
  background: var(--sf-surface);
}

.skip-link:not(:focus) { clip-path: inset(50%); }
.skip-link:focus { transform: translateY(0); }
.page-content {
  padding-top: calc(var(--sf-space-5) + env(safe-area-inset-top));
  padding-bottom: calc(var(--sf-space-8) + var(--sf-bottom-clearance));
}

.welcome-content { padding-bottom: calc(var(--sf-space-8) + env(safe-area-inset-bottom)); }

.bottom-nav {
  position: fixed;
  inset-block-end: 0;
  inset-inline: 0;
  z-index: 30;
  border-top: 1px solid var(--sf-line);
  background: color-mix(in srgb, var(--sf-surface) 92%, transparent);
  backdrop-filter: blur(12px);
  padding-bottom: env(safe-area-inset-bottom);
}

.bottom-nav-inner {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--sf-space-2);
  max-width: 38rem;
  padding-block: var(--sf-space-2);
}

.bottom-nav-link {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: var(--sf-space-2);
  min-height: var(--sf-control-height);
  padding-inline: var(--sf-space-3);
  border-radius: var(--sf-radius-pill);
  color: var(--sf-muted);
  font-size: var(--sf-text-sm);
  font-weight: 550;
  text-decoration: none;
  white-space: nowrap;
  transition: background-color 140ms ease, color 140ms ease;
}

.bottom-nav-icon { color: var(--sf-secondary); }
.bottom-nav-link[data-page='budget'] .bottom-nav-icon { color: var(--sf-accent-gold-text); }
.bottom-nav-link[data-page='transactions'] .bottom-nav-icon { color: var(--sf-accent-orange-text); }

.bottom-nav-link:hover {
  background: var(--sf-hover);
  color: var(--sf-primary);
}

.bottom-nav-link.is-active {
  background: var(--sf-accent-gold-bg);
  color: var(--sf-text);
  font-weight: 650;
}

.bottom-nav-link.is-active .bottom-nav-icon { color: var(--sf-accent-gold-text); }
.bottom-nav-link[data-page='transactions'].is-active { background: var(--sf-accent-orange-bg); }
.bottom-nav-link[data-page='transactions'].is-active .bottom-nav-icon { color: var(--sf-accent-orange-text); }

@media (max-width: 39rem) {
  .bottom-nav-inner {
    gap: var(--sf-space-1);
    padding-inline-start: max(var(--sf-space-2), env(safe-area-inset-left));
    padding-inline-end: max(var(--sf-space-2), env(safe-area-inset-right));
    padding-block: var(--sf-space-1);
  }
  .bottom-nav-link {
    flex-direction: column;
    gap: 0.2rem;
    padding: var(--sf-space-1) var(--sf-space-2);
    border-radius: var(--sf-radius-md);
    font-size: var(--sf-text-xs);
    line-height: 1.2;
  }
}
</style>
