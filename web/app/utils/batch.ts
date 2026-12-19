import type { BatchStatus, PayoutBatchSummary, PayoutStatus } from '~/types/api'

/** Progress text for a batch row: "4 chunks · 2,000 rows read" while ingesting, "1,180 of 1,200, 20 failed" after. */
export function batchProgress(batch: Pick<PayoutBatchSummary, 'status' | 'chunksImported' | 'rowsImported' | 'expectedItemCount' | 'itemCounts'>): string {
  if (batch.status === 'Uploaded') {
    return 'Waiting to start'
  }
  if (batch.status === 'Ingesting') {
    return `${formatCount(batch.chunksImported)} chunks · ${formatCount(batch.rowsImported)} rows read`
  }
  const failed = batch.itemCounts.Failed ?? 0
  const done = (batch.itemCounts.Succeeded ?? 0) + failed
  const total = batch.expectedItemCount ?? batch.rowsImported
  return `${formatCount(done)} of ${formatCount(total)}${failed ? `, ${formatCount(failed)} failed` : ''}`
}

/** "2222…2222": enough of an id to tell accounts apart until accounts get display names. */
export function shortId(id: string): string {
  const compact = id.replaceAll('-', '')
  return `${compact.slice(0, 4)}…${compact.slice(-4)}`
}

export type Tone = 'success' | 'warning' | 'danger' | 'neutral'

export function statusTone(status: BatchStatus | PayoutStatus): Tone {
  switch (status) {
    case 'Completed':
    case 'Succeeded':
      return 'success'
    case 'Ingesting':
    case 'Processing':
      return 'warning'
    case 'Failed':
    case 'PartiallyFailed':
      return 'danger'
    default:
      return 'neutral'
  }
}

/** Invalid rows are stored with amount 0 (the amount may not have been readable), so show a dash instead. */
export function isUnreadAmount(item: { failureCode: string | null, amount: number }): boolean {
  return item.failureCode === 'INVALID_ROW' && item.amount === 0
}
