<script setup lang="ts">
import type { PayoutBatch, PayoutBatchLedgerSummary, PayoutBatchStatusChange, PayoutItem, PayoutItemPage, PayoutStatus } from '~/types/api'
import { terminalBatchStatuses } from '~/types/api'

const route = useRoute()
const id = route.params.id as string
const base = `/api/payrail/payout-batches/${id}`

const [{ data: batch, error, refresh: refreshBatch }, { data: history, refresh: refreshHistory }, { data: ledger, refresh: refreshLedger }] = await Promise.all([
  useFetch<PayoutBatch>(base),
  useFetch<PayoutBatchStatusChange[]>(`${base}/status-history`),
  useFetch<PayoutBatchLedgerSummary>(`${base}/ledger-summary`),
])

useHead({ title: () => `${batch.value?.fileName ?? 'Batch'} — PayRail` })

const finished = computed(() => !!batch.value && terminalBatchStatuses.includes(batch.value.status))
const count = (s: PayoutStatus) => batch.value?.itemCounts[s] ?? 0
const amount = (s: PayoutStatus) => batch.value?.amountsByStatus[s] ?? 0

// Payout tables: failed, in flight (sent, waiting for the provider) or all, paged by line number.
type Tab = 'Failed' | 'Processing' | 'All'
const tab = ref<Tab>(count('Failed') > 0 ? 'Failed' : count('Processing') > 0 ? 'Processing' : 'All')
const items = ref<PayoutItem[]>([])
const nextAfterLine = ref<number | null>(null)
const loadingItems = ref(false)

async function loadItems(reset: boolean) {
  loadingItems.value = true
  try {
    const page = await $fetch<PayoutItemPage>(`${base}/items`, {
      query: { status: tab.value === 'All' ? undefined : tab.value, afterLine: reset ? undefined : nextAfterLine.value ?? undefined, take: 100 },
    })
    items.value = reset ? page.items : [...items.value, ...page.items]
    nextAfterLine.value = page.nextAfterLine
  }
  finally {
    loadingItems.value = false
  }
}
watch(tab, () => loadItems(true))

// Refresh every 4 seconds until the batch finishes.
let timer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  void loadItems(true)
  timer = setInterval(async () => {
    if (finished.value) {
      clearInterval(timer)
      return
    }
    await Promise.all([refreshBatch(), refreshHistory(), refreshLedger()])
    if (items.value.length <= 100) {
      await loadItems(true)
    }
  }, 4000)
})
onBeforeUnmount(() => clearInterval(timer))

async function copyId() {
  await navigator.clipboard.writeText(id)
}
</script>

<template>
  <div v-if="error" class="rounded-sm border border-outline-variant bg-error-container p-gutter-lg text-body-md text-on-error-container">
    {{ error.statusCode === 404 ? 'This batch does not exist, or it belongs to another organization.' : `Could not load the batch: ${error.statusMessage || error.message}` }}
    <NuxtLink to="/" class="ml-2 font-semibold underline">Back to overview</NuxtLink>
  </div>

  <div v-else-if="batch" class="flex flex-col gap-gutter-lg">
    <div class="flex flex-col gap-gutter-sm">
      <nav aria-label="Breadcrumb" class="flex items-center gap-1.5 text-body-sm text-on-surface-variant">
        <NuxtLink to="/" class="hover:text-primary hover:underline">Overview</NuxtLink>
        <span aria-hidden="true">/</span>
        <span class="font-mono text-mono-sm text-primary">{{ batch.fileName }}</span>
      </nav>
      <div class="flex flex-col justify-between gap-gutter-md lg:flex-row lg:items-start">
        <div class="flex flex-col gap-1.5">
          <div class="flex flex-wrap items-center gap-3">
            <h1 class="font-mono text-headline-lg text-primary">
              {{ batch.fileName }}
            </h1>
            <StatusPill :status="batch.status" />
            <button type="button" class="rounded-sm border border-outline-variant bg-surface-container-lowest px-2.5 py-1 font-mono text-mono-sm text-on-surface-variant hover:text-primary" title="Copy batch id" @click="copyId">
              {{ shortId(batch.id) }} ⧉
            </button>
          </div>
          <p class="text-body-sm text-on-surface-variant tabular">
            {{ formatCount(batch.expectedItemCount ?? batch.rowsImported) }} payouts · {{ formatMoney(batch.totalAmount, batch.currency) }}
            · Funding account {{ batch.currency }} · {{ shortId(batch.sourceAccountId) }} · Created {{ formatDateTime(batch.createdOnUtc) }}
          </p>
        </div>
        <div class="flex shrink-0 flex-wrap gap-gutter-sm">
          <a
            v-if="count('Failed')"
            :href="`${base}/items/export?status=Failed`"
            class="rounded-sm border border-outline-variant bg-surface-container-lowest px-4 py-2 text-label-lg font-semibold text-primary hover:bg-surface-container-low"
          >Download failed rows</a>
          <a :href="`${base}/items/export`" class="rounded-sm border border-outline-variant bg-surface-container-lowest px-4 py-2 text-label-lg font-semibold text-primary hover:bg-surface-container-low">
            Download all rows
          </a>
        </div>
      </div>
    </div>

    <section aria-label="Batch progress" class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg">
      <p v-if="batch.status === 'Uploaded' || batch.status === 'Ingesting'" class="text-body-md text-primary tabular">
        {{ batch.status === 'Uploaded' ? 'Waiting to start reading the file.' : `Reading the file: ${batchProgress(batch)}.` }}
        Funds are reserved chunk by chunk as rows are read.
      </p>
      <StackedBar :counts="batch.itemCounts" thick />
      <div class="grid grid-cols-1 gap-gutter-md sm:grid-cols-2 lg:grid-cols-4">
        <div v-for="s in ([['Succeeded', 'bg-success'], ['Processing', 'bg-warning'], ['Pending', 'bg-outline'], ['Failed', 'bg-tertiary']] as const)" :key="s[0]" class="flex items-center gap-2.5">
          <span class="h-2.5 w-2.5 shrink-0 rounded-full" :class="s[1]" aria-hidden="true" />
          <span class="text-body-sm tabular" :class="s[0] === 'Failed' && count('Failed') ? 'text-tertiary' : 'text-primary'">
            {{ s[0] }} <span class="font-mono">{{ formatCount(count(s[0])) }} · {{ formatMoney(amount(s[0]), batch.currency) }}</span>
          </span>
        </div>
      </div>
      <div v-if="ledger" class="flex flex-wrap items-center gap-gutter-xl border-t border-outline-variant pt-gutter-md">
        <div class="flex items-baseline gap-2">
          <span class="text-body-sm text-on-surface-variant">Reserved for this batch</span>
          <span class="font-mono text-mono-sm text-primary tabular">{{ formatMoney(ledger.reservedAmount, batch.currency) }}</span>
        </div>
        <div class="flex items-baseline gap-2">
          <span class="text-body-sm text-on-surface-variant">Settled</span>
          <span class="font-mono text-mono-sm text-primary tabular">{{ formatMoney(ledger.settlementAmount, batch.currency) }}</span>
        </div>
        <div class="flex items-baseline gap-2">
          <span class="text-body-sm text-on-surface-variant">Released</span>
          <span class="font-mono text-mono-sm text-primary tabular">{{ formatMoney(ledger.compensationAmount, batch.currency) }}</span>
        </div>
      </div>
    </section>

    <section class="grid grid-cols-1 items-start gap-gutter-lg lg:grid-cols-12">
      <div class="flex flex-col gap-gutter-md lg:col-span-8">
        <div v-if="count('Processing')" role="status" class="rounded-[6px] border border-outline-variant bg-warning-container p-gutter-md text-body-sm text-on-warning-container">
          {{ formatCount(count('Processing')) }} payouts were sent and the provider has not confirmed them yet. They stay in
          Processing with their funds reserved. Reconciliation checks with the provider; any still unconfirmed after 24 hours
          go to manual review. They are never failed automatically.
        </div>

        <div class="flex items-center gap-1.5 border-b border-outline-variant pb-3" role="tablist" aria-label="Payouts">
          <button
            v-for="t in ([['Failed', `Failed (${formatCount(count('Failed'))})`], ['Processing', `In flight (${formatCount(count('Processing'))})`], ['All', 'All payouts']] as const)"
            :key="t[0]"
            type="button"
            role="tab"
            :aria-selected="tab === t[0]"
            class="rounded-sm px-3.5 py-2 text-label-lg font-semibold tabular"
            :class="tab === t[0] ? 'bg-primary text-on-primary' : 'border border-outline-variant bg-surface-container-lowest text-on-surface-variant hover:text-primary'"
            @click="tab = t[0]"
          >
            {{ t[1] }}
          </button>
        </div>

        <div class="overflow-x-auto rounded-[6px] border border-outline-variant bg-surface-container-lowest">
          <table class="w-full border-collapse text-left">
            <thead>
              <tr class="border-b border-outline-variant bg-surface-container-low text-label-sm font-semibold text-on-surface-variant">
                <th class="px-3 py-3">Line</th>
                <th class="px-3 py-3">Recipient</th>
                <th class="px-3 py-3 text-right">Amount</th>
                <th class="px-3 py-3">Reference</th>
                <th v-if="tab === 'All'" class="px-3 py-3">Status</th>
                <th v-if="tab !== 'Processing'" class="px-3 py-3">Code</th>
                <th class="px-3 py-3">{{ tab === 'Processing' ? 'Sent' : 'Reason' }}</th>
              </tr>
            </thead>
            <tbody class="divide-y divide-outline-variant">
              <tr v-for="item in items" :key="item.id">
                <td class="whitespace-nowrap px-3 py-3.5 font-mono text-mono-sm text-on-surface-variant tabular">{{ formatCount(item.lineNumber) }}</td>
                <td class="whitespace-nowrap px-3 py-3.5 font-mono text-mono-sm text-primary tabular">{{ item.recipientIdentifier || '—' }}</td>
                <td class="whitespace-nowrap px-3 py-3.5 text-right font-mono text-mono-sm text-primary tabular">{{ isUnreadAmount(item) ? '—' : formatMoney(item.amount, item.currency) }}</td>
                <td class="px-3 py-3.5 font-mono text-mono-sm text-on-surface-variant">{{ item.externalReference ?? '—' }}</td>
                <td v-if="tab === 'All'" class="whitespace-nowrap px-3 py-3.5"><StatusPill :status="item.status" /></td>
                <td v-if="tab !== 'Processing'" class="whitespace-nowrap px-3 py-3.5">
                  <span v-if="item.failureCode" class="rounded-sm bg-error-container px-2 py-0.5 font-mono text-mono-sm text-on-error-container">{{ item.failureCode }}</span>
                </td>
                <td class="px-3 py-3.5 text-body-sm text-primary">{{ tab === 'Processing' ? formatDateTime(item.updatedOnUtc) : item.failureReason ?? '' }}</td>
              </tr>
              <tr v-if="!items.length && !loadingItems">
                <td colspan="7" class="px-3 py-6 text-center text-body-sm text-on-surface-variant">
                  {{ tab === 'Failed' ? 'No failed payouts.' : tab === 'Processing' ? 'No payouts waiting for the provider.' : 'No payouts yet.' }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <button
          v-if="nextAfterLine !== null"
          type="button"
          :disabled="loadingItems"
          class="self-center rounded-sm border border-outline-variant bg-surface-container-lowest px-4 py-2 text-label-lg font-semibold text-primary hover:bg-surface-container-low disabled:opacity-50"
          @click="loadItems(false)"
        >
          {{ loadingItems ? 'Loading…' : 'Load more' }}
        </button>
      </div>

      <aside class="flex flex-col gap-gutter-lg lg:col-span-4">
        <article class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg">
          <h2 class="border-b border-outline-variant pb-gutter-sm font-headline text-headline-md font-semibold text-primary">
            Status history
          </h2>
          <StatusTimeline :changes="history ?? []" :finished="finished" />
        </article>

        <article v-if="ledger" class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg">
          <h2 class="border-b border-outline-variant pb-gutter-sm font-headline text-headline-md font-semibold text-primary">
            Ledger for this batch
          </h2>
          <dl class="flex flex-col gap-2.5">
            <div v-for="row in ([['Reservation holds', ledger.holdCount, ledger.holdAmount], ['Settlements', ledger.settlementCount, ledger.settlementAmount], ['Compensation credits', ledger.compensationCount, ledger.compensationAmount]] as const)" :key="row[0]" class="flex items-center justify-between gap-2">
              <dt class="text-body-sm text-on-surface-variant">
                {{ row[0] }}
              </dt>
              <dd class="font-mono text-mono-sm text-primary tabular">
                {{ formatCount(row[1]) }} · {{ formatMoney(row[2], ledger.currency) }}
              </dd>
            </div>
          </dl>
          <p
            class="rounded-sm border border-outline-variant p-3 font-mono text-mono-sm tabular"
            :class="ledger.balanced ? 'bg-success-container text-on-success-container' : 'bg-error-container text-on-error-container'"
          >
            <template v-if="ledger.balanced">
              Holds − settlements − credits = reserved ({{ formatMoney(ledger.reservedAmount, ledger.currency) }}) ✓
            </template>
            <template v-else>
              Reserved {{ formatMoney(ledger.reservedAmount, ledger.currency) }} does not match payouts in flight
              {{ formatMoney(ledger.inFlightAmount, ledger.currency) }}. Refresh; if it persists, report it.
            </template>
          </p>
        </article>
      </aside>
    </section>
  </div>
</template>
