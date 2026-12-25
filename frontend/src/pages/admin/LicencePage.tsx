import { Alert, App, Button, Card, Descriptions, Space, Table, Tag, Typography, Upload } from 'antd'
import { CheckCircleTwoTone, MinusCircleOutlined, UploadOutlined } from '@ant-design/icons'
import { useQueryClient } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { errorText } from '../../components/forms'
import { useLicence, type Licence } from '../../licence'

const statusText: Record<Licence['status'], { text: string; color: string }> = {
  Development: { text: 'Development / demo: no licence needed', color: 'default' },
  Trial: { text: 'Trial', color: 'orange' },
  TrialOver: { text: 'Trial over: read-only', color: 'red' },
  Active: { text: 'Active', color: 'green' },
  Expiring: { text: 'Ending soon', color: 'orange' },
  Grace: { text: 'Ended: grace period', color: 'red' },
  Expired: { text: 'Ended: read-only', color: 'red' },
  WrongMachine: { text: 'For another computer', color: 'red' },
  WrongMachineOver: { text: 'For another computer: read-only', color: 'red' },
}

const date = (d?: string | null) => (d ? dayjs(d).format('D MMM YYYY') : '—')
const used = (n?: number | null, max?: number | null) => (max == null ? `${n ?? '—'} (no limit)` : `${n ?? '—'} of ${max}`)

/** Administration → Licence: the plan, its limits and end date, this computer's code, and adding a licence file. */
export function LicencePage() {
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data, isLoading } = useLicence()

  const install = async (file: File) => {
    try {
      const text = await file.text()
      const sum = await api.post<Licence>('/licence', { text })
      qc.setQueryData(['licence'], sum)
      message.success(`Licence added: ${sum.plan} plan`)
    } catch (e) {
      message.error(errorText(e))
    }
    return false
  }

  const s = data ? statusText[data.status] : undefined
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%' }}>
      <Card
        title="Licence"
        loading={isLoading}
        extra={can(P.AdminSettings) && (
          <Upload accept=".licence,.json,.txt" showUploadList={false} beforeUpload={install}>
            <Button type="primary" icon={<UploadOutlined />}>Add licence file</Button>
          </Upload>
        )}
      >
        {data && (
          <>
            {data.banner && <Alert type={data.banner.level} showIcon title={data.banner.text} style={{ marginBottom: 16 }} />}
            {data.problem && !data.banner && <Alert type="warning" showIcon title={data.problem} style={{ marginBottom: 16 }} />}
            <Descriptions bordered size="small" column={{ xs: 1, md: 2 }}>
              <Descriptions.Item label="Edition">{data.editionName}</Descriptions.Item>
              <Descriptions.Item label="Plan"><Tag color="blue">{data.plan}</Tag> {s && <Tag color={s.color}>{s.text}</Tag>}</Descriptions.Item>
              {data.licenceId && <Descriptions.Item label="Licence no.">{data.licenceId}</Descriptions.Item>}
              {data.customer && <Descriptions.Item label="Licensed to">{[data.customer, data.shop, data.town].filter(Boolean).join(', ')}</Descriptions.Item>}
              {data.planKind && <Descriptions.Item label="Type">{data.planKind === 'yearly' ? 'Yearly plan' : 'One-time licence'}</Descriptions.Item>}
              {data.issued && <Descriptions.Item label="Issued">{date(data.issued)}</Descriptions.Item>}
              <Descriptions.Item label={data.status === 'Trial' || data.status === 'TrialOver' ? 'Trial ends' : 'Ends'}>
                {data.ends ? date(data.ends) : data.status === 'Development' ? '—' : 'Never'}
                {data.daysLeft != null && data.daysLeft > 0 && ` (${data.daysLeft} days left)`}
              </Descriptions.Item>
              {data.graceEnds && <Descriptions.Item label="Grace period ends">{date(data.graceEnds)}</Descriptions.Item>}
              {data.supportUntil && <Descriptions.Item label="Support and updates until">{date(data.supportUntil)}</Descriptions.Item>}
              <Descriptions.Item label="Logins">{used(data.loginsUsed, data.loginsAllowed)}</Descriptions.Item>
              <Descriptions.Item label="Devices signed in now">{used(data.devicesInUse, data.devicesAllowed)}</Descriptions.Item>
              <Descriptions.Item label="Branches">{used(data.branchesUsed, data.branchesAllowed)}</Descriptions.Item>
              <Descriptions.Item label="This computer's code">
                <Typography.Text copyable strong>{data.machineCode}</Typography.Text>
              </Descriptions.Item>
              {data.licensedMachine && (
                <Descriptions.Item label="Licensed computer">{data.licensedMachine === '*' ? 'Any computer' : data.licensedMachine}</Descriptions.Item>
              )}
            </Descriptions>
            <Typography.Paragraph type="secondary" style={{ marginTop: 16, marginBottom: 0 }}>
              To get, renew or upgrade a licence, call {data.supportPhone} with this computer's code. You will get a licence file:
              add it here with <b>Add licence file</b>. Your bills, reports and data always stay open, even after a plan ends.
            </Typography.Paragraph>
          </>
        )}
      </Card>

      {data && data.catalogue.length > 0 && (
        <Card title="What your plan includes">
          <Table
            size="small"
            rowKey="key"
            pagination={false}
            dataSource={data.catalogue}
            columns={[
              { title: 'Feature', dataIndex: 'name' },
              { title: 'Needs', dataIndex: 'plan', width: 120, render: (p: string) => <Tag>{p}</Tag> },
              {
                title: 'In your plan', dataIndex: 'enabled', width: 130,
                render: (on: boolean) => (on ? <CheckCircleTwoTone twoToneColor="#52c41a" /> : <MinusCircleOutlined style={{ color: '#bbb' }} />),
              },
            ]}
          />
          <Typography.Paragraph type="secondary" style={{ marginTop: 12, marginBottom: 0 }}>
            Billing, returns, stock, purchases, customers' credit, GST returns and the day summary are in every plan.
          </Typography.Paragraph>
        </Card>
      )}
    </Space>
  )
}
