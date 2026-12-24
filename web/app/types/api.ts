/** Shapes of the PayRail API responses (PayRail.Api/Contracts). Keep in step with the C# records. */

export type BatchStatus = 'Uploaded' | 'Ingesting' | 'Processing' | 'Completed' | 'PartiallyFailed' | 'Failed'
export type PayoutStatus = 'Pending' | 'Processing' | 'Succeeded' | 'Failed'

export interface PayoutBatchSummary {
  id: string
  sourceAccountId: string
  fileName: string
  currency: string
  status: BatchStatus
  expectedItemCount: number | null
  totalAmount: number | null
  createdOnUtc: string
  completedOnUtc: string | null
  itemCounts: Partial<Record<PayoutStatus, number>>
  chunksImported: number
  rowsImported: number
}

export interface PayoutBatchPage {
  items: PayoutBatchSummary[]
  nextPageToken: string | null
}

export interface PayoutBatch {
  id: string
  sourceAccountId: string
  fileName: string
  currency: string
  status: BatchStatus
  chunkSize: number
  expectedItemCount: number | null
  totalAmount: number | null
  succeededCount: number | null
  failedCount: number | null
  createdOnUtc: string
  completedOnUtc: string | null
  itemCounts: Partial<Record<PayoutStatus, number>>
  amountsByStatus: Partial<Record<PayoutStatus, number>>
  chunksImported: number
  rowsImported: number
}

export interface PayoutBatchStatusChange {
  fromStatus: BatchStatus | null
  toStatus: BatchStatus
  reason: string | null
  occurredOnUtc: string
}

export interface PayoutBatchLedgerSummary {
  batchId: string
  currency: string
  holdCount: number
  holdAmount: number
  settlementCount: number
  settlementAmount: number
  compensationCount: number
  compensationAmount: number
  reservedAmount: number
  inFlightAmount: number
  balanced: boolean
}

export interface PayoutItem {
  id: string
  lineNumber: number
  recipientIdentifier: string
  amount: number
  currency: string
  externalReference: string | null
  providerReference: string | null
  status: PayoutStatus
  failureCode: string | null
  failureReason: string | null
  updatedOnUtc: string
}

export interface PayoutItemPage {
  items: PayoutItem[]
  nextAfterLine: number | null
}

export interface FundingAccount {
  id: string
  currency: string
  availableBalance: number
  reservedBalance: number
}

export interface CurrencyOpsSummary {
  currency: string
  paidOutCount: number
  paidOutAmount: number
  releasedCount: number
  releasedAmount: number
  failedCount: number
  processingCount: number
  availableBalance: number
  reservedBalance: number
}

export interface OpsSummary {
  fromUtc: string
  toUtc: string
  currencies: CurrencyOpsSummary[]
}

export interface PayoutBatchAccepted {
  batchId: string
  status: BatchStatus
  createdOnUtc: string
  statusUrl: string
}

/** RFC 9457 problem details, as the API returns for every error. */
export interface ProblemDetails {
  title?: string
  detail?: string
  status?: number
  errors?: Record<string, string[]>
}

export const terminalBatchStatuses: BatchStatus[] = ['Completed', 'PartiallyFailed', 'Failed']

export type UserRole = 'Uploader' | 'Approver' | 'Compliance' | 'Viewer' | 'Admin'
export type Permission = 'ViewPayouts' | 'CreateBatches' | 'ApproveBatches' | 'ReviewScreening' | 'ManageUsers' | 'ManageApiKeys'

/** GET /api/v1/me: who is signed in and what their roles allow. The API still checks every call. */
export interface CurrentUser {
  tenantId: string
  userId: string | null
  name: string
  email: string | null
  roles: UserRole[]
  permissions: Permission[]
}

export interface SignInResponse {
  accessToken: string
  tokenType: string
  expiresOnUtc: string
}
