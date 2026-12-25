import { useState, type ReactNode } from 'react'
import { App, Button, Card, Flex, Form, Input, Modal, Popconfirm, Segmented, Space, Table, Tag, type FormInstance } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { DeleteOutlined, EditOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Paged } from '../api/client'
import { useCan } from '../auth/store'
import { errorText, FieldGrid, showFieldErrors, type Field } from './forms'

export type CrudPageProps<T extends { id: number }> = {
  title: string
  /** One record, in lower case, for "New …" and "… saved". Defaults to the title less a final s. */
  singular?: string
  url: string
  columns: ColumnsType<T>
  fields: Field[]
  defaults?: Record<string, unknown>
  viewPerm?: string
  editPerm?: string
  modalWidth?: number
  /** Adjust a row before it is loaded into the form. */
  toForm?: (row: T) => Record<string, unknown>
  /** Adjust form values before they are sent. */
  fromForm?: (values: Record<string, any>, row?: T) => Record<string, unknown>
  rowActions?: (row: T) => ReactNode
  toolbar?: ReactNode
  activeFilter?: boolean
  canDelete?: boolean
  /** Called as the user changes the form, e.g. to fill in fields from another choice. */
  onValuesChange?: (changed: Record<string, any>, form: FormInstance) => void
}

/** A complete master-data screen: search, paged table, create/edit modal and delete. */
export function CrudPage<T extends { id: number }>(props: CrudPageProps<T>) {
  const { title, singular = title.replace(/s$/, '').toLowerCase(), url, columns, fields, defaults, editPerm, modalWidth = 720, toForm, fromForm, rowActions, toolbar, activeFilter, canDelete = true, onValuesChange } = props
  const { message } = App.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const [form] = Form.useForm()
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [search, setSearch] = useState('')
  const [active, setActive] = useState<string>('true')
  const [editing, setEditing] = useState<T | null | undefined>(undefined) // undefined = closed, null = new
  const [saving, setSaving] = useState(false)
  const editable = can(editPerm)

  const params = { page, pageSize, search, active: activeFilter ? (active === 'all' ? undefined : active) : undefined }
  const { data, isFetching, refetch } = useQuery({
    queryKey: [url, params],
    queryFn: () => api.get<Paged<T>>(url, params),
  })

  const open = (row: T | null) => {
    form.resetFields()
    form.setFieldsValue(row ? (toForm ? toForm(row) : row) : { ...defaults })
    setEditing(row)
  }

  const save = async () => {
    const values = await form.validateFields()
    const body = fromForm ? fromForm(values, editing ?? undefined) : { ...editing, ...values }
    setSaving(true)
    try {
      if (editing) await api.put(`${url}/${editing.id}`, body)
      else await api.post(url, body)
      message.success(`${singular[0].toUpperCase()}${singular.slice(1)} saved`)
      setEditing(undefined)
      qc.invalidateQueries({ queryKey: [url] })
    } catch (e) {
      if (!showFieldErrors(form, e)) message.error(errorText(e))
    } finally {
      setSaving(false)
    }
  }

  const remove = async (row: T) => {
    try {
      await api.del(`${url}/${row.id}`)
      message.success('Deleted')
      qc.invalidateQueries({ queryKey: [url] })
    } catch (e) {
      message.error(errorText(e))
    }
  }

  const actionCol: ColumnsType<T> = [
    {
      title: '',
      key: '_actions',
      width: 120,
      align: 'right',
      render: (_, row) => (
        <Space size={4}>
          {rowActions?.(row)}
          {editable && <Button size="small" icon={<EditOutlined />} onClick={() => open(row)} aria-label="Edit" />}
          {editable && canDelete && (
            <Popconfirm title="Delete this record?" onConfirm={() => remove(row)}>
              <Button size="small" danger icon={<DeleteOutlined />} aria-label="Delete" />
            </Popconfirm>
          )}
        </Space>
      ),
    },
  ]

  return (
    <Card
      title={title}
      extra={
        <Space>
          {toolbar}
          {editable && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => open(null)}>
              New
            </Button>
          )}
        </Space>
      }
    >
      <Flex gap={8} style={{ marginBottom: 12 }} wrap>
        <Input.Search
          placeholder="Search"
          allowClear
          style={{ maxWidth: 320 }}
          onSearch={(s) => {
            setSearch(s)
            setPage(1)
          }}
        />
        {activeFilter && (
          <Segmented
            value={active}
            onChange={(v) => setActive(String(v))}
            options={[
              { label: 'Active', value: 'true' },
              { label: 'Inactive', value: 'false' },
              { label: 'All', value: 'all' },
            ]}
          />
        )}
        <Button icon={<ReloadOutlined />} onClick={() => refetch()} aria-label="Refresh" />
      </Flex>
      <Table<T>
        rowKey="id"
        size="small"
        loading={isFetching}
        columns={[...columns, ...actionCol]}
        dataSource={data?.items}
        pagination={{
          current: page,
          pageSize,
          total: data?.total,
          showSizeChanger: true,
          showTotal: (t) => `${t} records`,
          onChange: (p, s) => {
            setPage(p)
            setPageSize(s)
          },
        }}
        onRow={(row) => ({ onDoubleClick: () => editable && open(row) })}
      />
      <Modal
        title={editing ? `Edit ${singular}` : `New ${singular}`}
        open={editing !== undefined}
        onCancel={() => setEditing(undefined)}
        onOk={save}
        okText="Save"
        confirmLoading={saving}
        width={modalWidth}
        destroyOnHidden
        forceRender
      >
        <Form form={form} layout="vertical" requiredMark="optional" onValuesChange={onValuesChange && ((changed) => onValuesChange(changed, form))}>
          <FieldGrid fields={fields} form={form} isNew={!editing} />
        </Form>
      </Modal>
    </Card>
  )
}

export const activeTag = (v: boolean) => (v ? <Tag color="green">Active</Tag> : <Tag>Inactive</Tag>)
