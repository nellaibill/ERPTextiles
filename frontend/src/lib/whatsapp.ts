/**
 * WhatsApp click-to-chat: opens WhatsApp (app or web) with the message typed in, ready to send. Free and needs no
 * account setup; sending without a click needs the paid WhatsApp Business Platform (see the AllBizERP platform plan).
 */
export function whatsAppLink(phone: string | null | undefined, text: string) {
  const digits = (phone ?? '').replace(/\D/g, '')
  const to = digits.length === 10 ? `91${digits}` : digits.length === 12 && digits.startsWith('91') ? digits : ''
  return `https://wa.me/${to}?text=${encodeURIComponent(text)}`
}

/** True when the number can receive a WhatsApp message (an Indian mobile number). */
export const canWhatsApp = (phone: string | null | undefined) => {
  const d = (phone ?? '').replace(/\D/g, '')
  return /^[6-9]\d{9}$/.test(d.length === 12 && d.startsWith('91') ? d.slice(2) : d)
}
