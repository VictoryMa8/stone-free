<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { signInDestination } from '../router'
import OwnerSignIn from './OwnerSignIn.vue'

const route = useRoute()
const router = useRouter()
const returnTo = computed(() => signInDestination(route.query.returnTo))
</script>

<template>
  <OwnerSignIn :key="returnTo" :return-to="returnTo" :google-failed="route.query.googleSignIn === 'failed'"
    @signed-in="router.replace(returnTo)" />
</template>
