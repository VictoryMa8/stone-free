<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import { api, errorMessage, sessionLost } from '../api'
import StoneFreeMark from '../components/StoneFreeMark.vue'
import googleDark from './assets/google-sign-in-dark.png'
import googleLight from './assets/google-sign-in-light.png'

const props = defineProps<{ preview?: boolean }>()
const route = useRoute()
const router = useRouter()
const options = ref<{ google: boolean; dev: boolean }>(props.preview ? { google: true, dev: true } : { google: false, dev: false })
const loaded = ref(props.preview)
const busy = ref(false)
const error = ref(route.query.error === 'google'
  ? 'Google sign-in did not complete. Use an allowed Google account and try again.' : '')

/** Only same-origin paths, so a crafted link cannot send someone elsewhere after sign-in. */
const returnTo = computed(() => {
  const value = route.query.returnTo
  return typeof value === 'string' && value.startsWith('/') && !value.startsWith('//') && !value.includes('\\')
    ? value : '/budget'
})
const googleHref = computed(() => props.preview ? '#' : `/api/auth/google?returnTo=${encodeURIComponent(returnTo.value)}`)

onMounted(async () => {
  if (props.preview) return
  try {
    options.value = await api('auth/options')
  } catch (cause) {
    error.value = errorMessage(cause, 'Sign-in options could not load.')
  } finally {
    loaded.value = true
  }
})

async function devSignIn() {
  if (props.preview) return
  busy.value = true
  error.value = ''
  try {
    await api('auth/dev', { body: {} })
    sessionLost.value = false
    await router.replace(returnTo.value)
  } catch (cause) {
    error.value = errorMessage(cause, 'Sign-in failed.')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UCard class="sf-panel sign-in">
    <div class="sign-in-content">
      <div class="sign-in-brand">
        <StoneFreeMark class="sign-in-mark" cutout="var(--sf-surface)" />
        <component :is="preview ? 'h2' : 'h1'" class="sf-section-title">Stone Free</component>
      </div>
      <p class="sf-muted">Sign in to see your budget, transactions, and accounts.</p>
      <p v-if="error" class="sign-in-error" role="alert">{{ error }}</p>
      <div v-if="loaded" class="sign-in-options">
        <UButton v-if="options.google" :to="googleHref" target="_self" aria-label="Sign in with Google"
          color="neutral" variant="ghost" class="sf-control google-sign-in">
          <img :src="googleLight" alt="" width="180" height="40" class="dark:hidden" />
          <img :src="googleDark" alt="" width="180" height="40" class="hidden dark:block" />
        </UButton>
        <UButton v-if="options.dev" label="Continue as Local Developer" icon="i-lucide-terminal" color="secondary"
          variant="outline" class="sf-control" :loading="busy" @click="devSignIn" />
        <p v-if="!options.google && !options.dev" class="sf-muted">No sign-in method is configured on the server.</p>
      </div>
    </div>
  </UCard>
</template>

<style scoped>
.sign-in { max-width: 26rem; width: 100%; margin: var(--sf-space-8) auto 0; }
.sign-in-content { display: grid; gap: var(--sf-space-4); }
.sign-in-brand { display: flex; align-items: center; gap: var(--sf-space-3); }
.sign-in-mark { width: 2.5rem; height: 2.5rem; }
.sign-in-error { color: var(--sf-status-negative); }
.sign-in-options { display: grid; justify-items: start; gap: var(--sf-space-3); }
.google-sign-in { padding: 0; }
.google-sign-in img { height: auto; }
</style>
