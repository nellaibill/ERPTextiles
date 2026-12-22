import { useEffect, useState } from 'react'
import { Alert, App, Button, Divider, Flex, Input, InputNumber, Modal, Select, Space, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { api } from '../../api/client'
import { errorText } from '../../components/forms'
import { money, round2 } from '../../lib/format'
import { paymentModes, type Payment, type PaymentMode } from '../docs/docMeta'

type Row = Payment & { key: number; voucherBalance?: number }
let k = 0

/** Split payment: cash (with change), UPI, card, credit voucher or on account. */
export function PaymentModal({ open, net, refund, allowCredit, onCancel, onConfirm, busy }: {
  open: boolean
  net: number
  /** Returns pay money back: no tendered cash, and a voucher is issued rather than redeemed. */
  refund?: boolean
  allowCredit: boolean
  busy?: boolean
  onCancel: () => void
  onConfirm: (payments: Payment[], tendered: number) => void
}) {
  const { message } = App.useApp()
  const [rows, setRows] = useState<Row[]>([])
  const [tendered, setTendered] = useState<number | null>(null)

  useEffect(() => {
    if (open) {
      setRows([{ key: ++k, mode: refund ? 'CreditVoucher' : 'Cash', amount: net }])
      setTendered(null)
    }
  }, [open, net, refund])

  const paid = round2(rows.reduce((s, r) => s + (r.amount || 0), 0))
  const balance = round2(net - paid)
  const cash = rows.filter((r) => r.mode === 'Cash').reduce((s, r) => s + (r.amount || 0), 0)
  const change = tendered && tendered > cash ? round2(tendered - cash) : 0
  const voucherMissing = !refund && rows.some((r) => r.mode === 'CreditVoucher' && r.voucherBalance === undefined)
  const ok = balance === 0 && !voucherMissing && rows.every((r) => r.amount > 0) && (!tendered || tendered >= cash)

  const setRow = (key: number, patch: Partial<Row>) => setRows(rows.map((r) => (r.key === key ? { ...r, ...patch } : r)))
  const all = (mode: PaymentMode) => setRows([{ key: ++k, mode, amount: net }])

  const checkVoucher = async (row: Row) => {
    if (!row.reference) return
    try {
      const v = await api.get<{ code: string; balance: number; status: string }>('/pos/vouchers/lookup', { code: row.reference })
      if (v.status !== 'Active' || v.balance <= 0) return message.error(`Voucher ${v.code} is ${v.status.toLowerCase()}`)
      const others = rows.filter((r) => r.key !== row.key).reduce((s, r) => s + (r.amount || 0), 0)
      setRow(row.key, { reference: v.code, voucherBalance: v.balance, amount: round2(Math.min(v.balance, net - others)) })
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const modes = paymentModes.filter((m) => (m.value !== 'Credit' || allowCredit) && (!refund || m.value !== 'Credit'))

  return (
    <Modal
      open={open}
      title={refund ? 'Refund' : 'Payment'}
      onCancel={onCancel}
      width={560}
      destroyOnHidden
      footer={[
        <Button key="c" onClick={onCancel}>Back (Esc)</Button>,
        <Button key="ok" type="primary" size="large" disabled={!ok} loading={busy} onClick={() => onConfirm(rows.map(({ mode, amount, reference }) => ({ mode, amount, reference })), tendered ?? 0)}>
          {refund ? 'Complete return' : 'Complete bill'} (Enter)
        </Button>,
      ]}
    >
      <div onKeyDown={(e) => { if (e.key === 'Enter' && ok && !busy && (e.target as HTMLElement).tagName !== 'BUTTON') onConfirm(rows.map(({ mode, amount, reference }) => ({ mode, amount, reference })), tendered ?? 0) }}>
        <Flex justify="space-between" align="center">
          <Typography.Text type="secondary">{refund ? 'Amount to refund' : 'Amount to collect'}</Typography.Text>
          <div className="pos-net">₹ {money(net)}</div>
        </Flex>
        {!refund && (
          <Space style={{ marginTop: 8 }}>
            <Button onClick={() => all('Cash')}>All cash</Button>
            <Button onClick={() => all('Upi')}>All UPI</Button>
            <Button onClick={() => all('Card')}>All card</Button>
          </Space>
        )}
        <Divider style={{ margin: '12px 0' }} />
        {rows.map((r) => (
          <Flex key={r.key} gap={8} style={{ marginBottom: 8 }} align="center">
            <Select style={{ width: 170 }} value={r.mode} options={modes} onChange={(mode) => setRow(r.key, { mode, reference: undefined, voucherBalance: undefined })} />
            <InputNumber style={{ width: 140 }} min={0} precision={2} value={r.amount} onChange={(v) => setRow(r.key, { amount: v ?? 0 })} autoFocus={rows.length > 1 && r.key === rows[rows.length - 1].key} />
            {r.mode === 'CreditVoucher' && !refund && (
              <Input.Search placeholder="Voucher code" value={r.reference} style={{ width: 180 }} enterButton="Check"
                onChange={(e) => setRow(r.key, { reference: e.target.value, voucherBalance: undefined })} onSearch={() => checkVoucher(r)} />
            )}
            {(r.mode === 'Card' || r.mode === 'Upi' || r.mode === 'Bank') && (
              <Input placeholder={r.mode === 'Card' ? 'Last 4 digits / approval' : 'Transaction ref.'} value={r.reference} style={{ width: 180 }}
                onChange={(e) => setRow(r.key, { reference: e.target.value })} />
            )}
            {r.voucherBalance !== undefined && <Typography.Text type="secondary">bal. {money(r.voucherBalance)}</Typography.Text>}
            {rows.length > 1 && <Button type="text" danger icon={<DeleteOutlined />} aria-label="Remove payment" onClick={() => setRows(rows.filter((x) => x.key !== r.key))} />}
          </Flex>
        ))}
        {!refund && balance > 0 && (
          <Button icon={<PlusOutlined />} onClick={() => setRows([...rows, { key: ++k, mode: rows.some((r) => r.mode === 'Upi') ? 'Card' : 'Upi', amount: balance }])}>
            Add another payment ({money(balance)} left)
          </Button>
        )}
        {balance !== 0 && <Alert style={{ marginTop: 8 }} type="warning" title={balance > 0 ? `₹ ${money(balance)} still to collect` : `Payments exceed the bill by ₹ ${money(-balance)}`} />}
        {!refund && cash > 0 && (
          <Flex gap={12} align="center" style={{ marginTop: 12 }}>
            <Typography.Text>Cash tendered</Typography.Text>
            <InputNumber size="large" min={0} precision={2} value={tendered} onChange={setTendered} style={{ width: 160 }} autoFocus={rows.length === 1} placeholder={money(cash)} />
            {change > 0 && <Typography.Title level={3} style={{ margin: 0 }}>Change ₹ {money(change)}</Typography.Title>}
            {tendered !== null && tendered > 0 && tendered < cash && <Typography.Text type="danger">Less than the cash due</Typography.Text>}
          </Flex>
        )}
        {refund && rows.some((r) => r.mode === 'CreditVoucher') && (
          <Typography.Paragraph type="secondary" style={{ marginTop: 8 }}>A credit voucher slip with a barcode is printed for the customer.</Typography.Paragraph>
        )}
      </div>
    </Modal>
  )
}
