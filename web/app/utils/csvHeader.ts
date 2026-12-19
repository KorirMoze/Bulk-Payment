/**
 * Reads the header of a payout CSV in the browser, to preview which columns PayRail will use before uploading.
 * Mirrors CsvPayoutStreamReader on the server (trim, lowercase, spaces → "_", first matching column wins). The
 * server decides; this preview only spares the user an upload that would be rejected.
 */
export type PayRailField = 'recipient' | 'amount' | 'currency' | 'reference' | 'name'

export const fieldLabels: Record<PayRailField, string> = {
  recipient: 'Recipient (MSISDN or account number)',
  amount: 'Amount',
  currency: 'Currency',
  reference: 'External reference (optional, unique in the batch)',
  name: 'Recipient name (optional)',
}

const aliases: Record<PayRailField, string[]> = {
  recipient: ['recipient_identifier', 'recipient', 'msisdn', 'phone', 'phone_number', 'account_number'],
  amount: ['amount'],
  currency: ['currency', 'currency_code'],
  reference: ['external_reference', 'reference', 'external_ref'],
  name: ['recipient_name', 'name'],
}

export const requiredFields: PayRailField[] = ['recipient', 'amount', 'currency']

export const recognisedHeaders = Object.values(aliases).flat()

export interface ColumnMapping {
  column: string
  sample: string
  field: PayRailField | null
}

export interface HeaderPreview {
  columns: ColumnMapping[]
  missing: PayRailField[]
}

/** Splits one CSV line, honouring quotes ("a,b" stays one field, "" is a quote). */
export function splitCsvLine(line: string): string[] {
  const fields: string[] = []
  let current = ''
  let quoted = false
  for (let i = 0; i < line.length; i++) {
    const char = line[i]
    if (quoted) {
      if (char === '"' && line[i + 1] === '"') {
        current += '"'
        i++
      }
      else if (char === '"') {
        quoted = false
      }
      else {
        current += char
      }
    }
    else if (char === '"') {
      quoted = true
    }
    else if (char === ',') {
      fields.push(current)
      current = ''
    }
    else {
      current += char
    }
  }
  fields.push(current)
  return fields
}

export function previewHeader(headerLine: string, sampleLine: string | undefined): HeaderPreview {
  const names = splitCsvLine(headerLine.replace(/^\uFEFF/, ''))
  const samples = sampleLine ? splitCsvLine(sampleLine) : []
  const normalized = names.map(n => n.trim().toLowerCase().replaceAll(' ', '_'))
  const owner = new Map<number, PayRailField>()
  for (const field of Object.keys(aliases) as PayRailField[]) {
    const index = normalized.findIndex(n => aliases[field].includes(n))
    if (index >= 0 && !owner.has(index)) {
      owner.set(index, field)
    }
  }

  const columns = names.map((column, index) => {
    const field = owner.get(index) ?? null
    const raw = (samples[index] ?? '').trim()
    return { column: column.trim(), sample: field === 'recipient' ? maskRecipient(raw) : raw, field }
  })
  const found = new Set(owner.values())
  return { columns, missing: requiredFields.filter(f => !found.has(f)) }
}

/** Same masking as the API (§7.4): 254712345104 → 2547****5104. */
export function maskRecipient(value: string): string {
  if (!value) {
    return ''
  }
  return value.length <= 8 ? '*'.repeat(value.length) : `${value.slice(0, 4)}****${value.slice(-4)}`
}
