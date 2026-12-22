import { useRef, useState } from 'react'
import { App, Input, Tag, type InputRef } from 'antd'
import { BarcodeOutlined } from '@ant-design/icons'
import { api } from '../api/client'
import { errorText } from './forms'
import type { VariantInfo } from './VariantPicker'

export type DocStatus = 'Draft' | 'Posted' | 'Cancelled'

export function StatusTag({ status }: { status?: DocStatus }) {
  if (!status) return null
  const color = status === 'Posted' ? 'green' : status === 'Cancelled' ? 'red' : 'gold'
  return <Tag color={color}>{status === 'Posted' ? 'Posted' : status}</Tag>
}

/**
 * A text box for barcode scanners (they type the code and press Enter).
 * Resolves item and roll barcodes; the parent decides what to do with the result.
 */
export function ScanBox({ locationId, onScan, placeholder = 'Scan barcode and press Enter', autoFocus, style }: {
  locationId?: number; onScan: (v: VariantInfo) => void; placeholder?: string; autoFocus?: boolean; style?: React.CSSProperties
}) {
  const { message } = App.useApp()
  const [value, setValue] = useState('')
  const [busy, setBusy] = useState(false)
  const ref = useRef<InputRef>(null)

  const lookup = async () => {
    const code = value.trim()
    if (!code) return
    setBusy(true)
    try {
      onScan(await api.get<VariantInfo>('/inventory/lookup', { code, locationId }))
      setValue('')
    } catch (e) {
      message.error(errorText(e))
      ref.current?.select()
    } finally {
      setBusy(false)
      ref.current?.focus()
    }
  }

  return (
    <Input
      ref={ref}
      prefix={<BarcodeOutlined />}
      value={value}
      onChange={(e) => setValue(e.target.value)}
      onPressEnter={lookup}
      placeholder={placeholder}
      disabled={busy}
      autoFocus={autoFocus}
      style={style}
      allowClear
    />
  )
}

let seq = 0
export const newKey = () => `k${Date.now()}-${++seq}`
