<script setup lang="ts">
import type { FundingAccount, PayoutBatchAccepted, ProblemDetails } from '~/types/api'
import type { HeaderPreview } from '~/utils/csvHeader'

useHead({ title: 'New batch — PayRail' })

const { data: accounts } = await useFetch<FundingAccount[]>('/api/payrail/accounts')

const accountId = ref(accounts.value?.[0]?.id ?? '')
const account = computed(() => accounts.value?.find(a => a.id === accountId.value))

const file = ref<File | null>(null)
const preview = ref<HeaderPreview | null>(null)
const rowCount = ref<number | null>(null)
const dragging = ref(false)
// The picker only works once Vue has hydrated; before that a chosen file would be silently dropped.
const ready = ref(false)
onMounted(() => { ready.value = true })
// One key per chosen file: a retry of the same upload replays the first answer instead of creating a second batch.
const idempotencyKey = ref('')

const uploading = ref(false)
const problem = ref<string[] | null>(null)

/** Files up to this size are counted in the browser; bigger ones are only previewed (header and first row). */
const countLimitBytes = 5 * 1024 * 1024

async function choose(selected: File | undefined | null) {
  problem.value = null
  preview.value = null
  rowCount.value = null
  file.value = selected ?? null
  if (!selected) {
    return
  }
  idempotencyKey.value = crypto.randomUUID()
  const head = await selected.slice(0, 64 * 1024).text()
  const lines = head.split(/\r?\n/).filter(l => l.trim().length > 0)
  if (lines.length === 0) {
    problem.value = ['The file is empty.']
    return
  }
  preview.value = previewHeader(lines[0]!, lines[1])
  if (selected.size <= countLimitBytes) {
    // Lines minus the header. A quoted field with a line break would count twice; the server's count is final.
    rowCount.value = (await selected.text()).split(/\r?\n/).filter(l => l.trim().length > 0).length - 1
  }
}

function onDrop(event: DragEvent) {
  dragging.value = false
  void choose(event.dataTransfer?.files?.[0])
}

const canUpload = computed(() => !!file.value && !!account.value && !!preview.value && preview.value.missing.length === 0 && !uploading.value)

async function upload() {
  if (!canUpload.value || !file.value || !account.value) {
    return
  }
  uploading.value = true
  problem.value = null
  try {
    const form = new FormData()
    form.append('file', file.value)
    form.append('sourceAccountId', account.value.id)
    form.append('currency', account.value.currency)
    const response = await fetch('/api/payrail/payout-batches/upload', {
      method: 'POST',
      headers: { 'Idempotency-Key': idempotencyKey.value },
      body: form,
    })

    if (response.status === 202) {
      const accepted = (await response.json()) as PayoutBatchAccepted
      await navigateTo(`/batches/${accepted.batchId}`)
      return
    }

    const details = (await response.json().catch(() => ({}))) as ProblemDetails
    if (response.status === 409) {
      problem.value = ['This upload is still being processed from an earlier attempt. Wait a moment, then try again.']
    }
    else {
      const fieldErrors = Object.values(details.errors ?? {}).flat()
      problem.value = [details.detail ?? details.title ?? `Upload failed (${response.status}).`, ...fieldErrors]
    }
  }
  catch {
    problem.value = ['Could not reach PayRail. Check your connection and try again; the same file will not be paid twice.']
  }
  finally {
    uploading.value = false
  }
}
</script>

<template>
  <div class="flex flex-col gap-gutter-xl">
    <div>
      <NuxtLink to="/" class="text-body-sm text-on-surface-variant hover:text-primary hover:underline">Overview</NuxtLink>
      <h1 class="mt-1 font-headline text-headline-lg font-semibold text-primary">
        New batch
      </h1>
    </div>

    <section class="grid grid-cols-1 items-stretch gap-gutter-lg lg:grid-cols-12">
      <article class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg lg:col-span-5">
        <h2 class="border-b border-outline-variant pb-gutter-sm font-headline text-headline-md font-semibold text-primary">
          Batch details
        </h2>
        <label class="flex flex-col gap-1.5">
          <span class="text-label-lg font-semibold text-primary">Funding account</span>
          <select v-model="accountId" class="rounded-sm border border-outline-variant bg-surface-container-lowest px-3 py-2 text-body-md text-primary tabular">
            <option v-for="a in accounts ?? []" :key="a.id" :value="a.id">
              {{ a.currency }} · {{ shortId(a.id) }} · {{ formatMoney(a.availableBalance, a.currency) }} available
            </option>
          </select>
        </label>
        <label class="flex flex-col gap-1.5">
          <span class="text-label-lg font-semibold text-primary">Currency</span>
          <input :value="account?.currency ?? ''" readonly class="w-32 cursor-not-allowed rounded-sm border border-outline-variant bg-surface-container-low px-3 py-2 font-mono text-mono-md text-on-surface-variant">
          <span class="text-body-sm text-on-surface-variant">A batch has one currency, matching its funding account. Every row's currency must match it.</span>
        </label>
      </article>

      <article class="flex flex-col gap-gutter-md rounded-[6px] border border-outline-variant bg-surface-container-lowest p-gutter-lg lg:col-span-7">
        <div class="flex items-center justify-between border-b border-outline-variant pb-gutter-sm">
          <h2 class="font-headline text-headline-md font-semibold text-primary">
            Upload CSV
          </h2>
          <a href="/api/payrail/payout-batches/template" class="text-label-lg font-semibold text-primary hover:underline">Download template</a>
        </div>
        <label
          class="flex flex-1 flex-col items-center justify-center gap-2 rounded-[6px] border border-dashed p-gutter-lg text-center transition-colors duration-100"
          :class="[dragging ? 'border-primary bg-surface-container' : 'border-outline-variant bg-surface-container-low', ready ? 'cursor-pointer' : 'cursor-wait opacity-60']"
          @dragover.prevent="dragging = true"
          @dragleave="dragging = false"
          @drop.prevent="onDrop"
        >
          <input type="file" accept=".csv,text/csv" class="sr-only" :disabled="!ready" @change="choose(($event.target as HTMLInputElement).files?.[0])">
          <template v-if="file">
            <span class="font-mono text-mono-md text-primary tabular">
              {{ file.name }} · {{ rowCount !== null ? `${formatCount(rowCount)} rows · ` : '' }}{{ formatCount(Math.ceil(file.size / 1024)) }} KB
            </span>
            <span class="text-label-lg font-semibold text-primary underline">Replace file</span>
          </template>
          <template v-else>
            <span class="text-body-md text-primary">Drop a CSV here or <span class="font-semibold underline">choose a file</span></span>
          </template>
        </label>
        <p class="text-body-sm text-on-surface-variant">
          CSV, UTF-8, first row is the header. Rows that can't be read are recorded as failed and never paid; the rest of the batch still goes ahead.
        </p>
      </article>
    </section>

    <section v-if="preview" class="flex flex-col gap-gutter-md">
      <div class="flex items-center justify-between">
        <h2 class="font-headline text-headline-md font-semibold text-primary">
          Columns
        </h2>
        <span class="text-body-sm text-on-surface-variant tabular">
          {{ preview.columns.filter(c => c.field).length }} used · {{ preview.columns.filter(c => !c.field).length }} ignored
        </span>
      </div>
      <div class="overflow-x-auto rounded-[6px] border border-outline-variant bg-surface-container-lowest">
        <table class="w-full border-collapse text-left">
          <thead>
            <tr class="border-b border-outline-variant bg-surface-container-low text-label-sm font-semibold text-on-surface-variant">
              <th class="px-4 py-3">Your column</th>
              <th class="px-4 py-3">First row</th>
              <th class="px-4 py-3">PayRail field</th>
              <th class="px-4 py-3 text-right">Status</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-outline-variant">
            <tr v-for="c in preview.columns" :key="c.column" :class="c.field ? '' : 'bg-surface-container-low'">
              <td class="px-4 py-3.5 font-mono text-mono-sm" :class="c.field ? 'text-primary' : 'text-on-surface-variant'">{{ c.column }}</td>
              <td class="px-4 py-3.5 font-mono text-mono-sm text-on-surface-variant tabular">{{ c.sample }}</td>
              <td class="px-4 py-3.5 text-body-sm" :class="c.field ? 'text-primary' : 'text-on-surface-variant'">{{ c.field ? fieldLabels[c.field] : 'Not used' }}</td>
              <td class="px-4 py-3.5 text-right">
                <span
                  class="rounded-full px-2.5 py-1 text-label-sm font-semibold"
                  :class="c.field ? 'bg-success-container text-on-success-container' : 'bg-surface-container-high text-on-surface-variant'"
                >{{ c.field ? 'Matched' : 'Ignored' }}</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <p v-if="preview.missing.length" class="rounded-sm border border-outline-variant bg-error-container p-3 text-body-sm text-on-error-container">
        Missing required column{{ preview.missing.length > 1 ? 's' : '' }}: {{ preview.missing.map(f => fieldLabels[f]).join(', ') }}.
        Rename the column to one of the recognised headers, or start from the template.
      </p>
      <p class="text-body-sm text-on-surface-variant">
        Recognised headers: <span class="font-mono text-mono-sm">{{ recognisedHeaders.join(', ') }}</span>
      </p>
    </section>

    <div v-if="problem" role="alert" class="rounded-sm border border-outline-variant bg-error-container p-3 text-body-sm text-on-error-container">
      <p v-for="line in problem" :key="line">
        {{ line }}
      </p>
    </div>

    <p class="text-body-sm text-on-surface-variant">
      Uploading reserves the funds and starts paying straight away. There is no approval step yet.
    </p>

    <footer class="sticky bottom-0 -mx-page-margin flex items-center justify-end gap-gutter-md border-t border-outline-variant bg-surface-container-lowest px-page-margin py-gutter-md">
      <NuxtLink to="/" class="rounded-sm px-4 py-2.5 text-label-lg font-semibold text-on-surface-variant hover:bg-surface-container-low hover:text-primary">
        Cancel
      </NuxtLink>
      <button
        type="button"
        :disabled="!canUpload"
        class="rounded-sm bg-primary px-5 py-2.5 text-label-lg font-semibold text-on-primary transition-colors duration-100 hover:bg-primary-container disabled:cursor-not-allowed disabled:opacity-50"
        @click="upload"
      >
        {{ uploading ? 'Uploading…' : 'Upload batch' }}
      </button>
    </footer>
  </div>
</template>
