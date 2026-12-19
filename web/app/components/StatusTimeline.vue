<script setup lang="ts">
import type { PayoutBatchStatusChange } from '~/types/api'

/** The batch's status history, oldest first, with a dashed final step while the batch is still running. */
defineProps<{ changes: PayoutBatchStatusChange[], finished: boolean }>()
</script>

<template>
  <ol class="flex flex-col gap-gutter-md">
    <li v-for="(change, index) in changes" :key="`${change.toStatus}-${change.occurredOnUtc}`" class="flex items-start gap-3">
      <span
        class="mt-0.5 inline-flex h-5 w-5 shrink-0 items-center justify-center rounded-full text-[11px]"
        :class="index === changes.length - 1 && !finished ? 'bg-warning-container text-on-warning-container' : 'bg-success-container text-on-success-container'"
        aria-hidden="true"
      >{{ index === changes.length - 1 && !finished ? '•' : '✓' }}</span>
      <div class="min-w-0">
        <p class="text-label-lg font-semibold text-primary">
          <template v-if="change.fromStatus">{{ statusLabel(change.fromStatus) }} → {{ statusLabel(change.toStatus) }}</template><template v-else>Batch created ({{ statusLabel(change.toStatus) }})</template>
        </p>
        <p class="text-body-sm text-on-surface-variant tabular">
          {{ index === 0 ? formatDateTime(change.occurredOnUtc) : formatTime(change.occurredOnUtc, true) }}
        </p>
        <p v-if="change.reason" class="mt-0.5 text-body-sm text-on-surface-variant tabular">
          {{ change.reason }}
        </p>
      </div>
    </li>
    <li v-if="!finished" class="flex items-start gap-3">
      <span class="mt-0.5 h-5 w-5 shrink-0 rounded-full border border-dashed border-outline bg-surface-container-low" aria-hidden="true" />
      <div>
        <p class="text-label-lg font-semibold text-on-surface-variant">
          Completed or partially failed
        </p>
        <p class="text-body-sm text-on-surface-variant">
          Set when every payout has succeeded or failed
        </p>
      </div>
    </li>
  </ol>
</template>
