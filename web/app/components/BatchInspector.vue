<script setup lang="ts">
import type { PayoutBatch, PayoutBatchLedgerSummary } from '~/types/api'

/** Right-hand panel on the overview for the selected batch. */
const props = defineProps<{ batchId: string }>()

const { data: batch } = useFetch<PayoutBatch>(() => `/api/payrail/payout-batches/${props.batchId}`, { lazy: true })
const { data: ledger } = useFetch<PayoutBatchLedgerSummary>(() => `/api/payrail/payout-batches/${props.batchId}/ledger-summary`, { lazy: true })

const awaitingProvider = computed(() => batch.value?.itemCounts.Processing ?? 0)
const failed = computed(() => batch.value?.itemCounts.Failed ?? 0)
</script>

<template>
  <article class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg">
    <template v-if="batch">
      <header class="flex items-start justify-between gap-3 border-b border-outline-variant pb-gutter-md">
        <div class="min-w-0">
          <span class="text-label-sm font-semibold text-on-surface-variant">Selected batch</span>
          <h2 class="mt-0.5 truncate font-mono text-mono-md font-medium text-primary">
            {{ batch.fileName }}
          </h2>
        </div>
        <StatusPill :status="batch.status" />
      </header>

      <div class="flex flex-col gap-2.5">
        <div class="flex items-center justify-between">
          <span class="text-label-lg font-semibold text-primary">Payout status</span>
          <span class="font-mono text-mono-sm text-on-surface-variant tabular">{{ formatCount(batch.expectedItemCount ?? batch.rowsImported) }} total</span>
        </div>
        <StackedBar :counts="batch.itemCounts" />
        <dl class="grid grid-cols-2 gap-x-4 gap-y-1.5 pt-1">
          <div v-for="s in (['Succeeded', 'Processing', 'Pending', 'Failed'] as const)" :key="s" class="flex items-center justify-between gap-2">
            <dt class="text-body-sm text-on-surface-variant">
              {{ s }}
            </dt>
            <dd class="font-mono text-mono-sm tabular" :class="s === 'Failed' && failed ? 'text-tertiary' : 'text-primary'">
              {{ formatCount(batch.itemCounts[s] ?? 0) }}
            </dd>
          </div>
        </dl>
      </div>

      <dl class="flex flex-col gap-2.5 border-t border-outline-variant pt-gutter-md">
        <div class="flex justify-between gap-2">
          <dt class="text-body-sm text-on-surface-variant">
            Funding account
          </dt>
          <dd class="font-mono text-mono-sm text-primary">
            {{ batch.currency }} · {{ shortId(batch.sourceAccountId) }}
          </dd>
        </div>
        <div class="flex justify-between gap-2">
          <dt class="text-body-sm text-on-surface-variant">
            Reserved for this batch
          </dt>
          <dd class="font-mono text-mono-sm text-primary tabular">
            {{ ledger ? formatMoney(ledger.reservedAmount, batch.currency) : '…' }}
          </dd>
        </div>
        <div class="flex justify-between gap-2">
          <dt class="text-body-sm text-on-surface-variant">
            Chunk size
          </dt>
          <dd class="font-mono text-mono-sm text-primary tabular">
            {{ formatCount(batch.chunkSize) }}
          </dd>
        </div>
      </dl>

      <div v-if="awaitingProvider" class="rounded-sm border border-outline-variant bg-warning-container p-3 text-body-sm text-on-warning-container">
        {{ formatCount(awaitingProvider) }} payouts are waiting for the provider to confirm. Their funds stay reserved until
        reconciliation confirms them. Nothing is released for an unknown outcome.
      </div>

      <footer class="flex flex-wrap items-center justify-end gap-2.5 border-t border-outline-variant pt-3">
        <a
          v-if="failed"
          :href="`/api/payrail/payout-batches/${batch.id}/items/export?status=Failed`"
          class="rounded-sm border border-outline-variant bg-surface-container-lowest px-3.5 py-2 text-label-lg font-semibold text-primary hover:bg-surface-container-low"
        >Download failed rows</a>
        <NuxtLink :to="`/batches/${batch.id}`" class="rounded-sm bg-primary px-4 py-2 text-label-lg font-semibold text-on-primary hover:bg-primary-container">
          Open batch
        </NuxtLink>
      </footer>
    </template>
    <p v-else class="text-body-sm text-on-surface-variant">
      Loading batch…
    </p>
  </article>
</template>
