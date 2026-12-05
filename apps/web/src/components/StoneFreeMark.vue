<script setup lang="ts">
withDefaults(defineProps<{ cutout?: string }>(), {
  cutout: 'var(--sf-page)',
})
</script>

<template>
  <svg viewBox="0 0 32 32" fill="none" xmlns="http://www.w3.org/2000/svg" aria-hidden="true">
    <path
      d="M14.2 12 C11.4 6.6, 6.4 2.6, 1.8 4.4 C3.2 8.2, 3.8 12.6, 7.6 14.4 C10.4 15.6, 12.6 15.2, 14 14.6 Z
         M17.8 12 C20.6 6.6, 25.6 2.6, 30.2 4.4 C28.8 8.2, 28.2 12.6, 24.4 14.4 C21.6 15.6, 19.4 15.2, 18 14.6 Z
         M13.8 15.4 C9.6 15.6, 6.2 17, 6.6 20.2 C6.9 22.6, 4.4 26, 2.8 27.6 C6.2 27, 8.4 24.2, 9.2 22.4 C11.4 22.8, 13.4 20.6, 14.4 17.6 Z
         M18.2 15.4 C22.4 15.6, 25.8 17, 25.4 20.2 C25.1 22.6, 27.6 26, 29.2 27.6 C25.8 27, 23.6 24.2, 22.8 22.4 C20.6 22.8, 18.6 20.6, 17.6 17.6 Z"
      fill="var(--sf-primary)"
    />
    <path d="M5.2 6.6 C7.6 6.8, 10 8.6, 11.4 11 C8.6 9.8, 6.4 8.2, 5.2 6.6 Z" :fill="cutout" />
    <path d="M26.8 6.6 C24.4 6.8, 22 8.6, 20.6 11 C23.4 9.8, 25.6 8.2, 26.8 6.6 Z" :fill="cutout" />
    <path d="M16 1.8 L17.7 3.6 L16 5.2 L14.3 3.6 Z" fill="var(--sf-secondary)" />
    <rect x="15.2" y="4.8" width="1.6" height="4.8" fill="var(--sf-secondary)" />
    <path
      d="M14.4 11.2 L16 29.8 L17.6 11.2 Z"
      fill="var(--sf-secondary)"
      :stroke="cutout"
      stroke-width="1.1"
      stroke-linejoin="round"
    />
    <path d="M16 11.4 L17.4 11.4 L16 29.2 Z" fill="color-mix(in srgb, var(--sf-secondary) 72%, #002b28)" />
    <path
      d="M11.6 10.3 L13 9.2 H19 L20.4 10.3 L19 11.4 H13 Z"
      fill="var(--sf-secondary)"
      :stroke="cutout"
      stroke-width="0.9"
      stroke-linejoin="round"
    />
  </svg>
</template>
