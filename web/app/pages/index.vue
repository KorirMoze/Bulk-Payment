<script setup lang="ts">
import type { FundingAccount, OpsSummary, PayoutBatchPage } from '~/types/api'

useHead({ title: 'Payouts overview — PayRail' })

const month = eatMonthRange()
const [{ data: accounts }, { data: summary }, { data: page, error }] = await Promise.all([
  useFetch<FundingAccount[]>('/api/payrail/accounts'),
  useFetch<OpsSummary>('/api/payrail/ops/summary', { query: { from: month.from, to: month.to } }),
  useFetch<PayoutBatchPage>('/api/payrail/payout-batches', { query: { take: 10 } }),
])

// Amounts in different currencies never add up, so the cards show one currency at a time.
const currencies = computed(() => summary.value?.currencies.map(c => c.currency) ?? [])
const currency = ref(accounts.value?.[0]?.currency ?? currencies.value[0] ?? 'KES')
const figures = computed(() => summary.value?.currencies.find(c => c.currency === currency.value))
const accountCount = computed(() => accounts.value?.filter(a => a.currency === currency.value).length ?? 0)

const selectedId = ref<string | null>(page.value?.items[0]?.id ?? null)
</script>

<template>
  <div class="flex flex-col gap-gutter-xl">
    <div class="flex flex-wrap items-end justify-between gap-gutter-md">
      <div>
        <h1 class="font-headline text-headline-lg font-semibold text-primary">
          Payouts overview
        </h1>
        <p class="mt-1 text-body-md text-on-surface-variant">
          Batches, reserved funds and payouts waiting for provider confirmation.
        </p>
      </div>
      <label v-if="currencies.length > 1" class="flex items-center gap-2 text-label-lg font-semibold text-on-surface-variant">
        Currency
        <select v-model="currency" class="rounded-sm border border-outline-variant bg-surface-container-lowest px-3 py-1.5 font-mono text-mono-md text-primary">
          <option v-for="c in currencies" :key="c" :value="c">{{ c }}</option>
        </select>
      </label>
    </div>

    <section aria-label="Key figures" class="grid grid-cols-1 gap-gutter-lg sm:grid-cols-2 lg:grid-cols-4">
      <KpiCard
        :label="`Paid out (${month.label})`"
        :value="formatMoney(figures?.paidOutAmount ?? 0, currency)"
        :hint="`${formatCount(figures?.paidOutCount ?? 0)} payouts succeeded`"
      />
      <KpiCard
        label="Reserved for payouts in flight"
        :value="formatMoney(figures?.reservedBalance ?? 0, currency)"
        :hint="`${formatCount(figures?.processingCount ?? 0)} awaiting provider confirmation`"
      />
      <KpiCard
        label="Available to pay out"
        :value="formatMoney(figures?.availableBalance ?? 0, currency)"
        :hint="`${accountCount} funding ${accountCount === 1 ? 'account' : 'accounts'}`"
      />
      <KpiCard
        :label="`Failed (${month.label})`"
        :value="`${formatCount(figures?.failedCount ?? 0)} payouts`"
        :hint="`${formatMoney(figures?.releasedAmount ?? 0, currency)} released back to available`"
        :danger="(figures?.failedCount ?? 0) > 0"
      />
    </section>

    <section aria-label="Recent batches" class="grid grid-cols-1 items-start gap-gutter-lg lg:grid-cols-12">
      <div class="flex flex-col gap-gutter-md lg:col-span-8">
        <div class="flex items-center justify-between">
          <h2 class="font-headline text-headline-md font-semibold text-primary">
            Recent batches
          </h2>
          <span class="text-body-sm text-on-surface-variant tabular">Showing {{ page?.items.length ?? 0 }} most recent</span>
        </div>

        <p v-if="error" class="rounded-sm border border-outline-variant bg-error-container p-3 text-body-sm text-on-error-container">
          Could not load batches: {{ error.statusMessage || error.message }}
        </p>

        <div v-else-if="page?.items.length" class="overflow-x-auto rounded-[6px] border border-outline-variant bg-surface-container-lowest">
          <table class="w-full border-collapse text-left">
            <thead>
              <tr class="border-b border-outline-variant bg-surface-container-low text-label-sm font-semibold text-on-surface-variant">
                <th class="px-3 py-3">File</th>
                <th class="px-3 py-3 text-right">Payouts</th>
                <th class="px-3 py-3">Status</th>
                <th class="px-3 py-3">Progress</th>
                <th class="px-3 py-3 text-right">Total</th>
                <th class="px-3 py-3">Created</th>
              </tr>
            </thead>
            <tbody class="divide-y divide-outline-variant">
              <tr
                v-for="b in page.items"
                :key="b.id"
                :aria-selected="b.id === selectedId"
                class="cursor-pointer transition-colors duration-100"
                :class="b.id === selectedId ? 'bg-surface-container-low' : 'hover:bg-surface-container-low'"
                @click="selectedId = b.id"
              >
                <td class="px-3 py-3.5 font-mono text-mono-sm text-primary">{{ b.fileName }}</td>
                <td class="px-3 py-3.5 text-right font-mono text-mono-sm text-primary tabular">{{ formatCount(b.expectedItemCount ?? b.rowsImported) }}</td>
                <td class="whitespace-nowrap px-3 py-3.5"><StatusPill :status="b.status" /></td>
                <td class="whitespace-nowrap px-3 py-3.5 text-body-sm tabular" :class="b.itemCounts.Failed ? 'text-tertiary' : 'text-on-surface-variant'">{{ batchProgress(b) }}</td>
                <td class="whitespace-nowrap px-3 py-3.5 text-right font-mono text-mono-sm text-primary tabular">{{ formatMoney(b.totalAmount, b.currency) }}</td>
                <td class="whitespace-nowrap px-3 py-3.5 text-body-sm text-on-surface-variant tabular">{{ formatDateTime(b.createdOnUtc) }}</td>
              </tr>
            </tbody>
          </table>
        </div>

        <div v-else class="rounded-[6px] border border-dashed border-outline-variant bg-surface-container-low p-gutter-xl text-center">
          <p class="text-body-md text-on-surface-variant">
            No batches yet.
          </p>
          <NuxtLink to="/batches/new" class="mt-3 inline-block rounded-sm bg-primary px-4 py-2 text-label-lg font-semibold text-on-primary">
            Upload CSV
          </NuxtLink>
        </div>
      </div>

      <aside v-if="selectedId" aria-label="Batch inspector" class="lg:col-span-4">
        <BatchInspector :key="selectedId" :batch-id="selectedId" />
      </aside>
    </section>
  </div>
</template>
