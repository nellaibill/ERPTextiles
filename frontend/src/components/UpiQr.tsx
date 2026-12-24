import { QRCode } from 'antd'
import { upiLink } from '../lib/bill'

/** A UPI QR with the amount filled in. Drawn as SVG so it prints sharp on thermal and laser printers. */
export function UpiQr({ upiId, payee, amount, note, size = 120 }: { upiId: string; payee: string; amount: number; note?: string; size?: number }) {
  return (
    <div style={{ display: 'inline-block', background: '#fff' }}>
      <QRCode type="svg" value={upiLink(upiId, payee, amount, note)} size={size} bordered={false} color="#000" bgColor="#fff" errorLevel="M" />
    </div>
  )
}
