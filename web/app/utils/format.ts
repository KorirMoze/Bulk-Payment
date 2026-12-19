/**
 * Display formatting from the PayRail voice rules: money as "KES 1,482,910.00" (ISO code first, the currency's minor
 * units), dates as "Dec 19, 2026 · 08:02 EAT". Minor units mirror the backend's CurrencyRegistry (§3.1).
 */
const minorUnits: Record<string, number> = { KES: 2, USD: 2, UGX: 0 }

export function formatMoney(amount: number | null | undefined, currency: string): string {
  if (amount === null || amount === undefined) {
    return '—'
  }
  const digits = minorUnits[currency.toUpperCase()] ?? 2
  const number = new Intl.NumberFormat('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(amount)
  return `${currency.toUpperCase()} ${number}`
}

export function formatCount(value: number | null | undefined): string {
  return value === null || value === undefined ? '—' : new Intl.NumberFormat('en-US').format(value)
}

const eatTimeZone = 'Africa/Nairobi'

/** "Dec 19, 2026 · 08:02 EAT" */
export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) {
    return '—'
  }
  const date = new Date(iso)
  const day = new Intl.DateTimeFormat('en-US', { timeZone: eatTimeZone, month: 'short', day: 'numeric', year: 'numeric' }).format(date)
  return `${day} · ${formatTime(iso)}`
}

/** "08:02 EAT", or "08:02:11 EAT" with seconds. */
export function formatTime(iso: string, seconds = false): string {
  const time = new Intl.DateTimeFormat('en-GB', {
    timeZone: eatTimeZone,
    hour: '2-digit',
    minute: '2-digit',
    second: seconds ? '2-digit' : undefined,
    hour12: false,
  }).format(new Date(iso))
  return `${time} EAT`
}

/** The calendar month containing `date`, in EAT (UTC+3, no daylight saving), as a UTC [from, to) range. */
export function eatMonthRange(date = new Date()): { from: string, to: string, label: string } {
  const eatOffsetMs = 3 * 60 * 60 * 1000
  const eat = new Date(date.getTime() + eatOffsetMs)
  const year = eat.getUTCFullYear()
  const month = eat.getUTCMonth()
  const from = new Date(Date.UTC(year, month, 1) - eatOffsetMs)
  const to = new Date(Date.UTC(year, month + 1, 1) - eatOffsetMs)
  const label = new Intl.DateTimeFormat('en-US', { month: 'short', timeZone: 'UTC' }).format(new Date(Date.UTC(year, month, 1)))
  return { from: from.toISOString(), to: to.toISOString(), label }
}

/** Batch and payout statuses as sentence-case labels: "PartiallyFailed" → "Partially failed". */
export function statusLabel(status: string): string {
  const spaced = status.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
  return spaced.charAt(0).toUpperCase() + spaced.slice(1)
}
