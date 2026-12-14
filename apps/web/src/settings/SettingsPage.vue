<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UIcon from '@nuxt/ui/components/Icon.vue'
import USelectMenu from '@nuxt/ui/components/SelectMenu.vue'
import { resetSyncOnOpen } from '../accounts/accounts'
import { api, errorMessage } from '../api'
import { forgetSession } from '../router'
import { themePreference, type ThemePreference } from '../theme/preference'

const themes = [
  { label: 'System', value: 'system', icon: 'i-lucide-monitor' },
  { label: 'Light', value: 'light', icon: 'i-lucide-sun' },
  { label: 'Dark', value: 'dark', icon: 'i-lucide-moon' },
] satisfies { label: string; value: ThemePreference; icon: string }[]

const router = useRouter()
const email = ref('')
const busy = ref(false)
const error = ref('')

onMounted(async () => {
  try {
    email.value = (await api<{ email: string }>('session')).email
  } catch {
    // The router handles a lost session.
  }
})

async function signOut() {
  busy.value = true
  error.value = ''
  try {
    await api('auth/sign-out', { body: {} })
    forgetSession()
    resetSyncOnOpen()
    await router.replace({ name: 'sign-in' })
  } catch (cause) {
    error.value = errorMessage(cause, 'Sign-out failed.')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="settings-page">
    <h1 class="sf-section-title">
      Settings <UIcon name="i-lucide-settings" aria-hidden="true" class="sf-section-icon" />
    </h1>

    <section aria-labelledby="appearance-heading">
      <UCard class="sf-panel">
        <div class="settings-row">
          <h2 id="appearance-heading" class="sf-section-title">
            Appearance <UIcon name="i-lucide-palette" aria-hidden="true" class="sf-section-icon" />
          </h2>
          <USelectMenu v-model="themePreference" aria-labelledby="appearance-heading" :items="themes" value-key="value"
            :search-input="false" :content="{ side: 'top', align: 'end' }" :ui="{ content: 'z-40 w-max min-w-(--reka-combobox-trigger-width)' }"
            class="sf-control appearance-select" />
        </div>
      </UCard>
    </section>

    <section aria-labelledby="account-heading">
      <UCard class="sf-panel">
        <div class="settings-row">
          <div>
            <h2 id="account-heading" class="sf-section-title">
              Signed In <UIcon name="i-lucide-user-round" aria-hidden="true" class="sf-section-icon" />
            </h2>
            <p v-if="email" class="sf-muted signed-in-as">{{ email }}</p>
          </div>
          <UButton label="Sign Out" icon="i-lucide-log-out" color="secondary" variant="outline" class="sf-control"
            :loading="busy" @click="signOut" />
        </div>
        <p v-if="error" class="settings-error" role="alert">{{ error }}</p>
      </UCard>
    </section>
  </div>
</template>

<style scoped>
.settings-page { display: grid; gap: var(--sf-space-5); }
.settings-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--sf-space-3);
}
.appearance-select { min-width: 9rem; }
.signed-in-as { margin-top: var(--sf-space-1); overflow-wrap: anywhere; }
.settings-error { margin-top: var(--sf-space-3); color: var(--sf-status-negative); }
</style>
