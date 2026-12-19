<script setup lang="ts">
import type { PayoutStatus } from '~/types/api'

/** Payouts by status as one horizontal bar: succeeded, processing, pending, failed. */
const props = withDefaults(defineProps<{ counts: Partial<Record<PayoutStatus, number>>, thick?: boolean }>(), { thick: false })

const segments = computed(() => {
  const order: Array<{ status: PayoutStatus, colour: string }> = [
    { status: 'Succeeded', colour: 'bg-success' },
    { status: 'Processing', colour: 'bg-warning' },
    { status: 'Pending', colour: 'bg-outline' },
    { status: 'Failed', colour: 'bg-tertiary' },
  ]
  const total = order.reduce((sum, s) => sum + (props.counts[s.status] ?? 0), 0)
  return order
    .map(s => ({ ...s, count: props.counts[s.status] ?? 0, width: total ? ((props.counts[s.status] ?? 0) / total) * 100 : 0 }))
    .filter(s => s.count > 0)
})

const label = computed(() => segments.value.map(s => `${formatCount(s.count)} ${s.status.toLowerCase()}`).join(', ') || 'No payouts yet')
</script>

<template>
  <div class="flex w-full overflow-hidden rounded-full bg-surface-container-high" :class="thick ? 'h-3.5' : 'h-2.5'" role="img" :aria-label="label">
    <div v-for="s in segments" :key="s.status" class="h-full" :class="s.colour" :style="{ width: `${s.width}%` }" />
  </div>
</template>
