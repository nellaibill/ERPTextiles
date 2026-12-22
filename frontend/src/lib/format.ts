import dayjs from 'dayjs'

const inr = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const qtyFmt = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 3 })

/** 12,34,567.89 (Indian grouping) */
export const money = (v?: number | null) => (v === undefined || v === null ? '' : inr.format(v))
/** ₹12,34,567.89 */
export const rupees = (v?: number | null) => (v === undefined || v === null ? '' : '₹' + inr.format(v))
export const qty = (v?: number | null) => (v === undefined || v === null ? '' : qtyFmt.format(v))
export const date = (v?: string | null) => (v ? dayjs(v).format('DD-MM-YYYY') : '')
export const dateTime = (v?: string | null) => (v ? dayjs(v).format('DD-MM-YYYY hh:mm A') : '')
export const today = () => dayjs().format('YYYY-MM-DD')
export const round2 = (v: number) => Math.round((v + Number.EPSILON) * 100) / 100

const ones = ['', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten', 'Eleven', 'Twelve',
  'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen']
const tens = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety']

function words(n: number): string {
  if (n < 20) return ones[n]
  if (n < 100) return tens[Math.floor(n / 10)] + (n % 10 ? ' ' + ones[n % 10] : '')
  if (n < 1000) return ones[Math.floor(n / 100)] + ' Hundred' + (n % 100 ? ' ' + words(n % 100) : '')
  if (n < 100000) return words(Math.floor(n / 1000)) + ' Thousand' + (n % 1000 ? ' ' + words(n % 1000) : '')
  if (n < 10000000) return words(Math.floor(n / 100000)) + ' Lakh' + (n % 100000 ? ' ' + words(n % 100000) : '')
  return words(Math.floor(n / 10000000)) + ' Crore' + (n % 10000000 ? ' ' + words(n % 10000000) : '')
}

/** Amount in words, Indian style: "Rupees One Lakh Twenty Thousand and Fifty Paise Only". */
export function amountInWords(v: number) {
  const r = Math.floor(Math.abs(v))
  const p = Math.round((Math.abs(v) - r) * 100)
  return `Rupees ${r === 0 ? 'Zero' : words(r)}${p ? ` and ${words(p)} Paise` : ''} Only`
}
