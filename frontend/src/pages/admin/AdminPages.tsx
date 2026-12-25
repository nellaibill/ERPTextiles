import { useState } from 'react'
import { App, Button, Card, Checkbox, Col, DatePicker, Form, Input, InputNumber, Modal, Row, Space, Switch, Table, Tag, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Paged } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { activeTag, CrudPage } from '../../components/CrudPage'
import { errorText } from '../../components/forms'
import { date, dateTime } from '../../lib/format'
import { useFeature } from '../../licence'

type User = { id: number; username: string; fullName: string; roleId: number; roleName?: string; branchIds: number[]; defaultBranchId: number; isActive: boolean; lastLoginAt?: string; version: number }

export function UsersPage() {
  return (
    <CrudPage<User>
      title="Users"
      url="/admin/users"
      viewPerm={P.AdminUsers}
      editPerm={P.AdminUsers}
      activeFilter
      defaults={{ isActive: true, branchIds: [], defaultBranchId: 1 }}
      columns={[
        { title: 'Username', dataIndex: 'username' },
        { title: 'Name', dataIndex: 'fullName' },
        { title: 'Role', dataIndex: 'roleName' },
        { title: 'Last sign-in', dataIndex: 'lastLoginAt', render: dateTime },
        { title: 'Status', dataIndex: 'isActive', render: activeTag },
      ]}
      fields={[
        { name: 'username', label: 'Username', required: true },
        { name: 'fullName', label: 'Full name', required: true },
        { name: 'roleId', label: 'Role', type: 'entity', url: '/admin/roles', required: true },
        { name: 'password', label: 'Password', type: 'password', extra: 'For an existing user, leave blank to keep the current password. The user must change it at next sign-in.' },
        { name: 'branchIds', label: 'Branches', type: 'entities', url: '/masters/branches', extra: 'Leave empty for all branches.' },
        { name: 'defaultBranchId', label: 'Default branch', type: 'entity', url: '/masters/branches', required: true },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Role = { id: number; name: string; description?: string; permissions: string[]; isSystem: boolean; version: number }
type PermGroup = { group: string; items: { code: string; label: string }[] }

export function RolesPage() {
  const { data: catalog } = useQuery({ queryKey: ['perm-catalog'], queryFn: () => api.get<PermGroup[]>('/admin/roles/permissions') })
  return (
    <CrudPage<Role>
      title="Roles"
      url="/admin/roles"
      viewPerm={P.AdminRoles}
      editPerm={P.AdminRoles}
      modalWidth={860}
      defaults={{ permissions: [] }}
      columns={[
        { title: 'Role', dataIndex: 'name' },
        { title: 'Description', dataIndex: 'description' },
        {
          title: 'Permissions',
          dataIndex: 'permissions',
          render: (p: string[]) => (p.includes('*') ? <Tag color="purple">Everything</Tag> : `${p.length} permissions`),
        },
        { title: '', dataIndex: 'isSystem', render: (s: boolean) => s && <Tag>System</Tag> },
      ]}
      fields={[
        { name: 'name', label: 'Role name', required: true },
        { name: 'description', label: 'Description' },
        {
          name: 'permissions',
          label: 'Permissions',
          type: 'custom',
          span: 24,
          render: () => (
            <Form.Item name="permissions" noStyle>
              <Checkbox.Group style={{ width: '100%' }}>
                <Row gutter={[16, 8]}>
                  {catalog?.map((g) => (
                    <Col span={12} key={g.group}>
                      <Card size="small" title={g.group}>
                        {g.items.map((i) => (
                          <div key={i.code}>
                            <Checkbox value={i.code}>{i.label}</Checkbox>
                          </div>
                        ))}
                      </Card>
                    </Col>
                  ))}
                </Row>
              </Checkbox.Group>
            </Form.Item>
          ),
        },
      ]}
    />
  )
}

type Series = { id: number; branchName: string; financialYear: string; docCode: string; prefix: string; nextNumber: number; padding: number }

export function NumberSeriesPage() {
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { data, isFetching } = useQuery({ queryKey: ['series'], queryFn: () => api.get<Series[]>('/admin/number-series') })
  const [editing, setEditing] = useState<Series>()
  const [form] = Form.useForm()

  const save = async () => {
    const v = await form.validateFields()
    try {
      await api.put(`/admin/number-series/${editing!.id}`, v)
      message.success('Saved')
      setEditing(undefined)
      qc.invalidateQueries({ queryKey: ['series'] })
    } catch (e) {
      message.error(errorText(e))
    }
  }

  return (
    <Card title="Number series">
      <Typography.Paragraph type="secondary">
        A series is created automatically the first time a document type is saved in a financial year. Numbers look like{' '}
        <code>SI/26-27/00001</code>. GST allows at most 16 characters.
      </Typography.Paragraph>
      <Table<Series>
        rowKey="id"
        size="small"
        loading={isFetching}
        dataSource={data}
        pagination={false}
        columns={[
          { title: 'Branch', dataIndex: 'branchName' },
          { title: 'Year', dataIndex: 'financialYear' },
          { title: 'Document', dataIndex: 'docCode' },
          { title: 'Prefix', dataIndex: 'prefix' },
          { title: 'Next number', dataIndex: 'nextNumber' },
          { title: 'Example', render: (_, r) => <code>{`${r.prefix}/${r.financialYear}/${String(r.nextNumber).padStart(r.padding, '0')}`}</code> },
          {
            title: '',
            render: (_, r) => (
              <Button
                size="small"
                onClick={() => {
                  form.setFieldsValue(r)
                  setEditing(r)
                }}
              >
                Edit
              </Button>
            ),
          },
        ]}
      />
      <Modal title="Edit number series" open={!!editing} onOk={save} onCancel={() => setEditing(undefined)} destroyOnHidden forceRender>
        <Form form={form} layout="vertical">
          <Form.Item name="prefix" label="Prefix" rules={[{ required: true, max: 8 }]}>
            <Input />
          </Form.Item>
          <Form.Item name="nextNumber" label="Next number" rules={[{ required: true }]}>
            <InputNumber min={1} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item name="padding" label="Digits" rules={[{ required: true }]}>
            <InputNumber min={1} max={8} style={{ width: '100%' }} />
          </Form.Item>
        </Form>
      </Modal>
    </Card>
  )
}

type Fy = { id: number; code: string; startDate: string; endDate: string; isClosed: boolean }

/** Lock the months whose GST returns are filed, so their figures stay as filed. */
function BooksLockCard() {
  const { message, modal } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data } = useQuery({ queryKey: ['books-lock'], queryFn: () => api.get<{ lockedUpTo?: string | null }>('/admin/books-lock') })
  const [pick, setPick] = useState<Dayjs | null>(null)
  const locked = data?.lockedUpTo ? dayjs(data.lockedUpTo) : null
  const lastMonthEnd = dayjs().subtract(1, 'month').endOf('month').startOf('day')
  const save = async (upTo: Dayjs | null) => {
    try {
      await api.put('/admin/books-lock', { lockedUpTo: upTo ? upTo.format('YYYY-MM-DD') : null })
      qc.invalidateQueries({ queryKey: ['books-lock'] })
      setPick(null)
      message.success(upTo ? `Entries up to ${upTo.format('DD-MM-YYYY')} are locked` : 'The lock is removed')
    } catch (e) {
      message.error(errorText(e))
    }
  }
  return (
    <Card title="Lock filed months" style={{ marginBottom: 16 }}>
      <Typography.Paragraph type="secondary">
        After filing GSTR-1 and GSTR-3B for a month, lock it. No bill, return, payment, receipt or stock entry dated on or before the lock
        can then be added or cancelled, so the figures stay as filed.
      </Typography.Paragraph>
      <Space wrap>
        <Typography.Text strong>{locked ? `Locked up to ${locked.format('DD-MM-YYYY')}` : 'Nothing is locked'}</Typography.Text>
        {can(P.AdminSettings) && (
          <>
            <Button type="primary" disabled={!!locked && !locked.isBefore(lastMonthEnd, 'day')} onClick={() => save(lastMonthEnd)}>
              Lock up to {lastMonthEnd.format('DD MMM YYYY')}
            </Button>
            <DatePicker
              format="DD-MM-YYYY"
              placeholder="Another day"
              value={pick}
              onChange={setPick}
              disabledDate={(d) => d.isAfter(dayjs(), 'day')}
            />
            <Button disabled={!pick} onClick={() => pick && save(pick)}>
              Lock up to that day
            </Button>
            {locked && (
              <Button
                danger
                onClick={() =>
                  modal.confirm({
                    title: 'Remove the lock?',
                    content: 'Entries in filed months could be changed again. Do this only to correct a return.',
                    okText: 'Remove the lock',
                    okButtonProps: { danger: true },
                    onOk: () => save(null),
                  })
                }
              >
                Remove the lock
              </Button>
            )}
          </>
        )}
      </Space>
    </Card>
  )
}

export function FinancialYearsPage() {
  // Locking filed months is in the Gold plan.
  const monthLock = useFeature()('month-lock')
  return (
    <>
      {monthLock && <BooksLockCard />}
      <YearsCard />
    </>
  )
}

function YearsCard() {
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const { data } = useQuery({ queryKey: ['fy'], queryFn: () => api.get<Fy[]>('/admin/financial-years') })
  const toggle = async (fy: Fy, closed: boolean) => {
    try {
      await api.post(`/admin/financial-years/${fy.id}/close`, undefined, { closed })
      qc.invalidateQueries({ queryKey: ['fy'] })
    } catch (e) {
      message.error(errorText(e))
    }
  }
  return (
    <Card title="Financial years">
      <Typography.Paragraph type="secondary">
        Years run April to March and are created automatically. Close a year once its books are final; closed years accept no new entries.
      </Typography.Paragraph>
      <Table<Fy>
        rowKey="id"
        size="small"
        dataSource={data}
        pagination={false}
        columns={[
          { title: 'Year', dataIndex: 'code' },
          { title: 'From', dataIndex: 'startDate', render: date },
          { title: 'To', dataIndex: 'endDate', render: date },
          {
            title: 'Closed',
            dataIndex: 'isClosed',
            render: (c: boolean, r) => <Switch checked={c} disabled={!can(P.AdminSettings)} onChange={(v) => toggle(r, v)} />,
          },
        ]}
      />
    </Card>
  )
}

type Audit = { id: number; at: string; userName?: string; action: string; entity: string; entityId?: string; changes?: string }

export function AuditPage() {
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const { data, isFetching } = useQuery({
    queryKey: ['audit', page, search],
    queryFn: () => api.get<Paged<Audit>>('/admin/audit', { page, pageSize: 50, search }),
  })
  return (
    <Card title="Audit log">
      <Space style={{ marginBottom: 12 }}>
        <Input.Search placeholder="User name or record id" allowClear onSearch={(s) => { setSearch(s); setPage(1) }} style={{ width: 280 }} />
      </Space>
      <Table<Audit>
        rowKey="id"
        size="small"
        loading={isFetching}
        dataSource={data?.items}
        pagination={{ current: page, pageSize: 50, total: data?.total, onChange: setPage, showSizeChanger: false }}
        columns={[
          { title: 'When', dataIndex: 'at', render: dateTime, width: 170 },
          { title: 'User', dataIndex: 'userName', width: 120 },
          { title: 'Action', dataIndex: 'action', width: 90, render: (a: string) => <Tag color={a === 'Delete' ? 'red' : a === 'Create' ? 'green' : 'blue'}>{a}</Tag> },
          { title: 'Record', render: (_, r) => `${r.entity} #${r.entityId}`, width: 200 },
          { title: 'Changes', dataIndex: 'changes', render: (c?: string) => c && <code style={{ fontSize: 12, wordBreak: 'break-all' }}>{c}</code> },
        ]}
      />
    </Card>
  )
}
