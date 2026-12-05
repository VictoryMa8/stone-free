<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import UButton from '@nuxt/ui/components/Button.vue'
import UFormField from '@nuxt/ui/components/FormField.vue'
import UInput from '@nuxt/ui/components/Input.vue'
import UModal from '@nuxt/ui/components/Modal.vue'
import { postedDateLabel } from './ledger'
import type { PostedDates } from './ledger'

const props = defineProps<PostedDates>()
const emit = defineEmits<{ select: [dates: PostedDates] }>()
const open = ref(false)
const dates = ref<PostedDates>({ from: '', through: '' })
const errorId = useId()
const invalidRange = computed(() => dates.value.from && dates.value.through && dates.value.from > dates.value.through)
const label = computed(() => postedDateLabel(props.from, props.through) || 'Any Date')

function openPicker(isOpen: boolean) {
  if (isOpen) dates.value = { from: props.from, through: props.through }
}

watch(() => ({ ...dates.value }), value => {
  if (open.value && !invalidRange.value && (value.from !== props.from || value.through !== props.through))
    emit('select', value)
})

function clearDates() {
  emit('select', { from: '', through: '' })
  open.value = false
}
</script>

<template>
  <UModal v-model:open="open" title="Posted Date" description="Choose either date or both."
    @update:open="openPicker">
    <UButton icon="i-lucide-calendar-days" :aria-label="`Posted Date, ${label}`" :title="`Posted Date, ${label}`"
      :color="from || through ? 'secondary' : 'neutral'" :variant="from || through ? 'soft' : 'outline'"
      class="sf-control size-[var(--sf-control-height)] justify-center p-0" />
    <template #body>
      <div class="date-picker">
        <div class="date-fields">
          <UFormField label="From" name="dateFrom" class="min-w-0">
            <UInput v-model="dates.from" type="date" :aria-invalid="Boolean(invalidRange)"
              :aria-describedby="invalidRange ? errorId : undefined"
              class="w-full" :ui="{ base: 'sf-control w-full min-w-0' }" />
          </UFormField>
          <UFormField label="Through" name="dateThrough" class="min-w-0">
            <UInput v-model="dates.through" type="date" :aria-invalid="Boolean(invalidRange)"
              :aria-describedby="invalidRange ? errorId : undefined"
              class="w-full" :ui="{ base: 'sf-control w-full min-w-0' }" />
          </UFormField>
        </div>
        <p v-if="invalidRange" :id="errorId" class="date-error" role="alert">From must be on or before Through.</p>
        <UButton v-if="from || through || dates.from || dates.through" label="Clear Dates" variant="ghost"
          class="sf-control justify-self-start" @click="clearDates" />
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.date-picker, .date-fields { display: grid; gap: var(--sf-space-4); min-width: 0; }
.date-fields { grid-template-columns: repeat(2, minmax(0, 1fr)); }
.date-error { color: var(--sf-status-negative); }

@media (width < 26rem) {
  .date-fields { grid-template-columns: minmax(0, 1fr); }
}
</style>
