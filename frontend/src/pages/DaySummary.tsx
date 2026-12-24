import { useState } from 'react'
import { App, Button, DatePicker, Flex, Input, Modal, Typography } from 'antd'
import { CopyOutlined, WhatsAppOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { api } from '../api/client'
import { errorText } from '../components/forms'
import { whatsAppLink } from '../lib/whatsapp'

type DaySummary = { date: string; ownerPhone: string | null; text: string }

/**
 * One click for the owner's end-of-day message: sales, GST, how bills were paid, money in and out, dues, cash, low
 * stock and best sellers. Sent on WhatsApp to the owner's number (Company settings), or copied for anywhere else.
 */
export function DaySummaryButton() {
  const { message } = App.useApp()
  const [open, setOpen] = useState(false)
  const [day, setDay] = useState<Dayjs>(dayjs())
  const iso = day.format('YYYY-MM-DD')
  const { data, error, isFetching } = useQuery({
    queryKey: ['day-summary', iso],
    queryFn: () => api.get<DaySummary>(`/dashboard/day-summary?date=${iso}`),
    enabled: open,
  })
  return (
    <>
      <Button icon={<WhatsAppOutlined />} onClick={() => { setDay(dayjs()); setOpen(true) }}>Day summary</Button>
      <Modal title="Day summary" open={open} onCancel={() => setOpen(false)} footer={null} destroyOnHidden>
        <Flex vertical gap={12}>
          <DatePicker value={day} onChange={(d) => d && setDay(d)} format="DD-MM-YYYY" allowClear={false}
            disabledDate={(d) => d.isAfter(dayjs(), 'day')} style={{ width: 160 }} />
          {error
            ? <Typography.Text type="danger">{errorText(error)}</Typography.Text>
            : <Input.TextArea readOnly value={data?.text ?? 'Loading…'} autoSize={{ minRows: 8, maxRows: 16 }} style={{ fontFamily: 'inherit' }} />}
          <Flex gap={8} wrap>
            <Button icon={<CopyOutlined />} disabled={!data}
              onClick={() => navigator.clipboard.writeText(data!.text).then(() => message.success('Copied'))}>Copy</Button>
            <Button type="primary" icon={<WhatsAppOutlined />} disabled={!data || isFetching}
              href={data ? whatsAppLink(data.ownerPhone, data.text) : undefined} target="_blank" rel="noopener noreferrer">
              {data?.ownerPhone ? `Send to owner (${data.ownerPhone})` : 'Open WhatsApp'}
            </Button>
          </Flex>
          {data && !data.ownerPhone && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              Add the owner's WhatsApp number in Company settings to send it straight to them.
            </Typography.Text>
          )}
        </Flex>
      </Modal>
    </>
  )
}
