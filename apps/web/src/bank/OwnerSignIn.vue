<script setup lang="ts">
import { onMounted, ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UCollapsible from '@nuxt/ui/components/Collapsible.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import UInput from '@nuxt/ui/components/Input.vue'
import { bankRequest } from './api'
import googleLight from './assets/google-sign-in-light.png'
import googleDark from './assets/google-sign-in-dark.png'

const props = defineProps<{ preview?: boolean; returnTo?: string; googleFailed?: boolean }>()
const emit = defineEmits<{ signedIn: [] }>()
const googleFailure = 'Google sign-in could not be completed. Use the owner’s Google account and try again.'
const googleLink = ref(props.preview ? '#owner-sign-in-preview' : '')
const passphraseOpen = ref(false)
const password = ref('')
const busy = ref(false)
const error = ref(props.preview || props.googleFailed ? googleFailure : '')

onMounted(async () => {
  if (props.preview) return
  try {
    const { googleSignInUrl } = await bankRequest<{ googleSignInUrl: string | null }>('sign-in/options')
    if (googleSignInUrl) {
      const url = new URL(googleSignInUrl)
      url.searchParams.set('returnTo', props.returnTo ?? '/budget')
      googleLink.value = url.href
    }
  } catch {
    // The passphrase form is available even if sign-in options could not be loaded.
  }
})

async function signIn() {
  if (props.preview) return
  busy.value = true
  error.value = ''
  try {
    await bankRequest('sign-in', { password: password.value })
    emit('signedIn')
  } catch (cause) {
    error.value = cause instanceof Error ? cause.message : 'Sign-in failed.'
  } finally {
    password.value = ''
    busy.value = false
  }
}
</script>

<template>
  <UCard class="sf-panel sign-in">
    <div class="sign-in-form">
      <component :is="preview ? 'h2' : 'h1'" class="sf-section-title" tabindex="-1">
        Owner Sign-In <UIcon name="i-lucide-lock-keyhole" aria-hidden="true" class="sf-section-icon" />
      </component>
      <p v-if="error" class="sign-in-error" role="alert">{{ error }}</p>
      <div class="sign-in-options">
        <UButton v-if="googleLink" :to="googleLink" target="_self" aria-label="Sign in with Google" color="neutral" variant="ghost"
          class="sf-control google-sign-in">
          <img :src="googleLight" alt="" width="180" height="40" class="dark:hidden" />
          <img :src="googleDark" alt="" width="180" height="40" class="hidden dark:block" />
        </UButton>
        <UCollapsible class="passphrase" :open="!googleLink || passphraseOpen" @update:open="passphraseOpen = $event">
          <template v-if="googleLink" #default>
            <UButton label="Use Owner Passphrase" type="button" color="neutral" variant="ghost"
              :trailing-icon="passphraseOpen ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'"
              class="sf-control passphrase-toggle" :ui="{ base: 'passphrase-toggle', trailingIcon: 'passphrase-chevron' }"
              :disabled="busy" />
          </template>
          <template #content>
            <form class="sign-in-form" @focusin="passphraseOpen = true" @submit.prevent="signIn">
              <UFormField label="Owner Passphrase" name="password">
                <UInput v-model="password" type="password" autocomplete="current-password" required
                  class="w-full" :ui="{ base: 'sf-control' }" />
              </UFormField>
              <div><UButton label="Sign In" type="submit" class="sf-control" :loading="busy" /></div>
            </form>
          </template>
        </UCollapsible>
      </div>
    </div>
  </UCard>
</template>

<style scoped>
.sign-in { max-width: 26rem; width: 100%; margin-inline: auto; }
.sign-in-form { display: grid; gap: var(--sf-space-4); }
.sign-in-error { color: var(--sf-status-negative); }
.sign-in-options { display: grid; gap: var(--sf-space-2); }
.google-sign-in { width: fit-content; max-width: 100%; padding: 0; justify-content: flex-start; }
.google-sign-in img { height: auto; }
.passphrase { min-width: 0; }
.passphrase-toggle {
  width: 100%;
  justify-content: space-between;
  padding-inline: 0;
  color: var(--sf-text);
  font-weight: 500;
}
:deep(.passphrase-chevron) { width: 1.25rem; height: 1.25rem; color: var(--sf-muted); }
.passphrase-toggle[aria-expanded="true"] { margin-bottom: var(--sf-space-3); }
</style>
