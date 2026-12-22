import { useState } from 'react'
import { Alert, App, Button, Card, Checkbox, Descriptions, Flex, Input, InputNumber, Space, Table, Typography } from 'antd'
import { api, type Paged } from '../../api/client'
import { errorText } from '../../components/forms'
import { date, money, qty } from '../../lib/format'
import { newKey } from '../../components/docs'
import { useCompany } from '../admin/CompanyPage'
import type { Payment, TradeDoc, TradeLine, TradeListRow } from '../docs/docMeta'
import { PaymentModal } from './PaymentModal'
import { OpenShiftCard } from './ShiftsPage'
import { PrintReceipt, TerminalChooser, usePosTerminal } from './posShared'

type ReturnLine = TradeLine & { include: boolean; maxQty: number }

/** Counter return against a bill: scan the bill's barcode, pick what comes back, refund or issue a credit voucher. */
export function PosReturnsPage() {
  const pos = usePosTerminal()
  const { message } = App.useApp()
  const { data: company } = useCompany()
  const [code, setCode] = useState('')
  const [source, setSource] = useState<TradeDoc>()
  const [draft, setDraft] = useState<TradeDoc>()
  const [lines, setLines] = useState<ReturnLine[]>([])
  const [calc, setCalc] = useState<TradeDoc>()
  const [paying, setPaying] = useState(false)
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState<TradeDoc>()
  /** Why the bill found cannot be returned (for example, everything on it already came back). */
  const [blocked, setBlocked] = useState<string>()

  if (pos.terminals.isLoading || pos.shiftLoading) return <Card loading />
  if (!pos.terminal) return <TerminalChooser terminals={pos.terminals.data?.items} onChoose={pos.setTerminalId} />
  if (!pos.shift) return <OpenShiftCard terminal={pos.terminal} onOpened={() => pos.refetchShift()} onChangeTerminal={() => pos.setTerminalId(undefined)} />
  const terminal = pos.terminal

  const findBill = async () => {
    const no = code.trim()
    if (!no) return
    reset(false)
    try {
      const list = await api.get<Paged<TradeListRow>>('/docs', { type: 'SalesInvoice', channel: 'Counter', search: no, pageSize: 5 })
      const row = list.items.find((r) => r.docNo?.toUpperCase() === no.toUpperCase()) ?? (list.items.length === 1 ? list.items[0] : undefined)
      if (!row) return message.error(`Bill ${no} was not found`)
      if (row.status !== 'Posted') return message.error(`Bill ${row.docNo} is ${row.status.toLowerCase()}`)
      setSource(await api.get<TradeDoc>(`/docs/${row.id}`))
      try {
        const d = await api.get<TradeDoc>(`/docs/${row.id}/convert`, { to: 'SalesReturn' })
        setDraft(d)
        setLines(d.lines.map((l) => ({ ...l, key: newKey(), include: false, maxQty: l.qty })))
      } catch (e) {
        setBlocked(errorText(e))   // kept on screen with the bill, not a passing message
      }
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const reset = (clearCode = true) => {
    setSource(undefined)
    setDraft(undefined)
    setLines([])
    setCalc(undefined)
    setBlocked(undefined)
    if (clearCode) setCode('')
  }

  const chosen = lines.filter((l) => l.include && l.qty > 0)
  const toReturn = (): TradeDoc | undefined => draft && {
    ...draft, terminalId: terminal.id, locationId: terminal.locationId, lines: chosen.map(({ include: _i, maxQty: _m, ...l }) => l),
  }

  const review = async () => {
    const d = toReturn()
    if (!d || chosen.length === 0) return
    try {
      setCalc(await api.post<TradeDoc>('/docs/calculate', d))
      setPaying(true)
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const complete = async (payments: Payment[]) => {
    const d = toReturn()
    if (!d) return
    setBusy(true)
    try {
      const r = await api.post<TradeDoc>('/pos/checkout', { ...d, payments })
      setPaying(false)
      setDone(r)
      reset()
      setTimeout(() => window.print(), 150)
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const setLine = (key: string, patch: Partial<ReturnLine>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))

  return (
    <Card title={`Counter return · ${terminal.name}`}>
      <Flex gap={8} style={{ marginBottom: 16 }}>
        <Input.Search size="large" placeholder="Scan or type the bill number (e.g. CS/26-27/00012)" value={code} autoFocus enterButton="Find bill"
          onChange={(e) => setCode(e.target.value)} onSearch={findBill} style={{ maxWidth: 520 }} />
        {source && <Button onClick={() => reset()}>Start over</Button>}
      </Flex>

      {done && (
        <Alert type="success" style={{ marginBottom: 16 }} closable={{ onClose: () => setDone(undefined) }}
          title={`Return ${done.docNo} completed: ₹${money(done.netAmount)} ${done.payments.map((p) => p.mode === 'CreditVoucher' ? `as credit voucher ${p.reference}` : `refunded by ${p.mode.toLowerCase()}`).join(', ')}`}
          action={<Button onClick={() => window.print()}>Print again</Button>} />
      )}
      {done && <PrintReceipt doc={done} company={company} terminalName={terminal.name} />}

      {source && (
        <>
          <Descriptions size="small" column={4} style={{ marginBottom: 12 }}
            items={[
              { label: 'Bill', children: source.docNo },
              { label: 'Date', children: date(source.date) },
              { label: 'Customer', children: [source.partyName, source.partyPhone].filter(Boolean).join(' · ') },
              { label: 'Bill amount', children: `₹${money(source.netAmount)}` },
            ]} />
          {blocked && <Alert type="info" showIcon title={blocked} />}
        </>
      )}
      {source && draft && (
        <>
          <Table<ReturnLine> size="small" rowKey="key" dataSource={lines} pagination={false}
            columns={[
              { title: 'Return', width: 70, render: (_, l) => <Checkbox checked={l.include} onChange={(e) => setLine(l.key, { include: e.target.checked })} /> },
              { title: 'Item', render: (_, l) => <>{l.description} {l.lotNo && <Typography.Text type="secondary">Roll {l.lotNo}</Typography.Text>}</> },
              { title: 'Can return', width: 110, align: 'right', render: (_, l) => `${qty(l.maxQty)} ${l.uom}` },
              {
                title: 'Qty returned', width: 140, render: (_, l) => (
                  <InputNumber size="small" min={0} max={l.maxQty} precision={l.trackLots ? 2 : 0} value={l.qty} disabled={!l.include}
                    onChange={(v) => setLine(l.key, { qty: Math.min(v ?? 0, l.maxQty) })} />
                ),
              },
              { title: 'Rate', width: 100, align: 'right', render: (_, l) => money(l.rate) },
            ]}
          />
          <Space style={{ marginTop: 16 }}>
            <Button type="primary" size="large" disabled={chosen.length === 0} onClick={review}>Refund…</Button>
            <Typography.Text type="secondary">{chosen.length} item(s) selected. For an exchange, issue a credit voucher and use it on the new bill.</Typography.Text>
          </Space>
        </>
      )}

      <PaymentModal open={paying} refund net={calc?.netAmount ?? 0} allowCredit={false} busy={busy} onCancel={() => setPaying(false)} onConfirm={(p) => complete(p)} />
    </Card>
  )
}
