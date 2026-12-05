<script setup lang="ts">
import { ref } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UCard from '@nuxt/ui/components/Card.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UInput from '@nuxt/ui/components/Input.vue'
import { bankRequest } from './api'

const emit = defineEmits<{ signedIn: [] }>()
const password = ref('')
const busy = ref(false)
const error = ref('')

async function signIn() {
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
    <form class="sign-in-form" @submit.prevent="signIn">
      <h2>Owner Sign-In</h2>
      <p v-if="error" class="sign-in-error" role="alert">{{ error }}</p>
      <UFormField label="Owner Passphrase" name="password">
        <UInput v-model="password" type="password" autocomplete="current-password" required
          class="w-full" :ui="{ base: 'sf-control' }" />
      </UFormField>
      <div><UButton label="Sign In" type="submit" class="sf-control" :loading="busy" /></div>
    </form>
  </UCard>
</template>

<style scoped>
.sign-in { max-width: 26rem; width: 100%; margin-inline: auto; }
.sign-in-form { display: grid; gap: var(--sf-space-4); }
.sign-in-error { color: var(--sf-status-negative); }
</style>
