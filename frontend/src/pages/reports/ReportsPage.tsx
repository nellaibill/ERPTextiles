import { useState } from 'react'
import { App, Button, Card, Col, DatePicker, Empty, Input, Modal, Row, Typography } from 'antd'
import { ExportOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { Link, useParams } from 'react-router'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText } from '../../components/forms'
import { reportFeatures, useFeature } from '../../licence'
import { fyStart, ReportView, type ReportInfo } from './ReportView'

/** /reports (catalogue) and /reports/:key (one report). */
export function ReportsPage() {
  const { key } = useParams()
  if (key) return <ReportView key={key} reportKey={key} />
  return <ReportCatalogue />
}

function ReportCatalogue() {
  const can = useCan()
  const has = useFeature()
  const [search, setSearch] = useState('')
  const [tally, setTally] = useState(false)
  const { data, isLoading } = useQuery({ queryKey: ['reports'], queryFn: () => api.get<ReportInfo[]>('/reports'), staleTime: 10 * 60_000 })
  const s = search.trim().toLowerCase()
  const shown = (data ?? []).filter((r) => has(reportFeatures[r.key]) && (!s || r.title.toLowerCase().includes(s) || r.description.toLowerCase().includes(s)))
  const groups = [...new Set(shown.map((r) => r.group))]

  return (
    <Card
      title="Reports"
      loading={isLoading}
      extra={
        <>
          <Input.Search placeholder="Find a report" allowClear style={{ width: 240, marginRight: 8 }} onChange={(e) => setSearch(e.target.value)} />
          {can(P.ReportsFinancial) && has('tally-export') && <Button icon={<ExportOutlined />} onClick={() => setTally(true)}>Export to Tally</Button>}
        </>
      }
    >
      {groups.length === 0 && <Empty description="No reports match." />}
      <Row gutter={[16, 16]}>
        {groups.map((g) => (
          <Col key={g} xs={24} md={12} xl={8}>
            <Card size="small" title={g}>
              <ul className="report-list">
                {shown.filter((r) => r.group === g).map((r) => (
                  <li key={r.key}>
                    <Link to={`/reports/${r.key}`}>{r.title}</Link>
                    <div>{r.description}</div>
                  </li>
                ))}
              </ul>
            </Card>
          </Col>
        ))}
      </Row>
      {tally && <TallyExport onClose={() => setTally(false)} />}
    </Card>
  )
}

function TallyExport({ onClose }: { onClose: () => void }) {
  const { message } = App.useApp()
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs(fyStart()), dayjs()])
  const [busy, setBusy] = useState(false)
  const run = async () => {
    setBusy(true)
    try {
      const [from, to] = range.map((d) => d.format('YYYY-MM-DD'))
      await api.download('/accounts/tally-export', `tally-${from}-${to}.xml`, { from, to })
      onClose()
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }
  return (
    <Modal open title="Export to Tally" okText="Download XML" onOk={run} confirmLoading={busy} onCancel={onClose} destroyOnHidden>
      <Typography.Paragraph>
        Creates a Tally XML file with all ledgers (customers and suppliers under Sundry Debtors / Sundry Creditors) and every
        voucher in the period. In Tally, open the company and use <b>Import → Masters</b>, then <b>Import → Transactions</b> with the same file.
      </Typography.Paragraph>
      <DatePicker.RangePicker format="DD-MM-YYYY" value={range} allowClear={false} onChange={(r) => r && setRange([r[0]!, r[1]!])} />
    </Modal>
  )
}
