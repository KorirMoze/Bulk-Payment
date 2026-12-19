<script setup lang="ts">
defineProps<{ label: string, value: string, hint?: string, danger?: boolean }>()
</script>

<template>
  <article class="flex h-full flex-col justify-between gap-3 rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg">
    <h2 class="text-label-lg font-semibold text-on-surface-variant">
      {{ label }}
    </h2>
    <div>
      <p class="font-mono text-headline-md font-medium tabular" :class="danger ? 'text-tertiary' : 'text-primary'">
        {{ value }}
      </p>
      <p v-if="hint" class="mt-1 text-body-sm text-on-surface-variant tabular">
        {{ hint }}
      </p>
    </div>
  </article>
</template>
