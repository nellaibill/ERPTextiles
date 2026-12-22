import { useState } from 'react'
import { Alert, App, Button, Card, DatePicker, Flex, Radio, Space, Steps, Table, Typography, Upload } from 'antd'
import { CheckCircleOutlined, DownloadOutlined, InboxOutlined } from '@ant-design/icons'
import dayjs, { type Dayjs } from 'dayjs'
import { useNavigate } from 'react-router'
import { api } from '../../api/client'
import { errorText } from '../../components/forms'

type Kind = 'Items' | 'Parties' | 'OpeningStock'
type ImportResult = { committed: boolean; rows: number; created: number; updated: number; errors: { row: number; message: string }[]; notes: string[] }

const kinds: { value: Kind; label: string; help: string }[] = [
  { value: 'Items', label: 'Items and variants', help: 'One row per variant (size / colour). Rows with the same item code, or the same name when there is no code, become one item. Existing codes are updated.' },
  { value: 'Parties', label: 'Customers and suppliers', help: 'One row per party, with opening balance. A party is updated when its code, GSTIN or name already exists.' },
  { value: 'OpeningStock', label: 'Opening stock', help: 'Quantities per location. Creates a draft opening stock journal for each location, which you review and post.' },
]

/** Import from Excel: download the template, fill it, check it, then import. Nothing is saved unless every row is valid. */
export function ImportPage() {
  const { message } = App.useApp()
  const nav = useNavigate()
  const [kind, setKind] = useState<Kind>('Items')
  const [file, setFile] = useState<File>()
  const [date, setDate] = useState<Dayjs>(dayjs())
  const [result, setResult] = useState<ImportResult>()
  const [busy, setBusy] = useState(false)

  const run = async (commit: boolean) => {
    if (!file) return
    const form = new FormData()
    form.append('file', file)
    setBusy(true)
    try {
      const r = await api.post<ImportResult>(`/admin/import/${kind}`, form, { commit, date: kind === 'OpeningStock' ? date.format('YYYY-MM-DD') : undefined })
      setResult(r)
      if (r.committed) message.success(`Imported: ${r.created} new, ${r.updated} updated`)
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  const reset = (k?: Kind) => {
    if (k) setKind(k)
    setFile(undefined)
    setResult(undefined)
  }
  const step = result?.committed ? 3 : result ? 2 : file ? 1 : 0
  const info = kinds.find((k) => k.value === kind)!

  return (
    <Card title="Import from Excel">
      <Steps current={step} size="small" style={{ marginBottom: 20, maxWidth: 760 }}
        items={[{ title: 'Download template' }, { title: 'Upload filled sheet' }, { title: 'Check' }, { title: 'Import' }]} />
      <Space orientation="vertical" size="middle" style={{ width: '100%', maxWidth: 900 }}>
        <Radio.Group value={kind} onChange={(e) => reset(e.target.value)} optionType="button" buttonStyle="solid"
          options={kinds.map((k) => ({ value: k.value, label: k.label }))} />
        <Typography.Paragraph type="secondary" style={{ margin: 0 }}>{info.help}</Typography.Paragraph>
        <Flex gap={12} wrap align="center">
          <Button icon={<DownloadOutlined />}
            onClick={() => api.download(`/admin/import/${kind}/template`, `import-${kind.toLowerCase()}.xlsx`).catch((e) => message.error(errorText(e)))}>
            Download template
          </Button>
          {kind === 'OpeningStock' && (
            <Space>
              <Typography.Text>Stock as on</Typography.Text>
              <DatePicker format="DD-MM-YYYY" value={date} allowClear={false} onChange={(d) => d && setDate(d)} />
            </Space>
          )}
        </Flex>
        <Upload.Dragger accept=".xlsx" maxCount={1} showUploadList={!!file}
          beforeUpload={(f) => { setFile(f); setResult(undefined); return false }}
          onRemove={() => reset()} fileList={file ? [{ uid: '1', name: file.name, status: 'done' }] : []}>
          <p className="ant-upload-drag-icon"><InboxOutlined /></p>
          <p className="ant-upload-text">Click or drop the filled .xlsx file here</p>
          <p className="ant-upload-hint">Keep the header row from the template. The first sheet is read.</p>
        </Upload.Dragger>
        <Space>
          <Button onClick={() => run(false)} disabled={!file || result?.committed} loading={busy && !result}>Check file</Button>
          <Button type="primary" onClick={() => run(true)} loading={busy && !!result}
            disabled={!result || result.errors.length > 0 || result.committed}>
            Import {result && !result.committed && result.errors.length === 0 ? `${result.rows} rows` : ''}
          </Button>
        </Space>

        {result && (
          result.errors.length > 0 ? (
            <Alert type="error" showIcon title={`${result.errors.length} row(s) need fixing. Nothing was saved.`}
              description="Correct these rows in the sheet, then upload it again." />
          ) : result.committed ? (
            <Alert type="success" icon={<CheckCircleOutlined />} showIcon title={`Imported ${result.rows} rows: ${result.created} new, ${result.updated} updated.`}
              action={kind === 'OpeningStock' ? <Button size="small" onClick={() => nav('/inventory/journals/Opening')}>Open journals</Button> : undefined} />
          ) : (
            <Alert type="info" showIcon title={`All ${result.rows} rows are valid: ${result.created} will be created, ${result.updated} updated.`}
              description="Press Import to save them." />
          )
        )}
        {!!result?.notes.length && (
          <Alert type="warning" showIcon title="Notes" description={<ul style={{ margin: 0, paddingLeft: 18 }}>{result.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>} />
        )}
        {!!result?.errors.length && (
          <Table size="small" rowKey={(r) => `${r.row}-${r.message}`} dataSource={result.errors} pagination={result.errors.length > 50 ? { pageSize: 50 } : false}
            columns={[{ title: 'Row', dataIndex: 'row', width: 70 }, { title: 'Problem', dataIndex: 'message' }]} />
        )}
      </Space>
    </Card>
  )
}
