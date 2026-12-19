<script setup lang="ts">
import type { BatchStatus, PayoutStatus } from '~/types/api'

const props = defineProps<{ status: BatchStatus | PayoutStatus }>()

const styles = {
  success: 'bg-success-container text-on-success-container',
  warning: 'bg-warning-container text-on-warning-container',
  danger: 'bg-error-container text-on-error-container',
  neutral: 'bg-surface-container-high text-on-surface-variant',
} as const

const dots = { success: 'bg-success', warning: 'bg-warning', danger: 'bg-tertiary', neutral: 'bg-outline' } as const

const tone = computed(() => statusTone(props.status))
</script>

<template>
  <span class="inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-label-sm font-semibold" :class="styles[tone]">
    <span class="h-1.5 w-1.5 rounded-full" :class="dots[tone]" aria-hidden="true" />
    {{ statusLabel(status) }}
  </span>
</template>
