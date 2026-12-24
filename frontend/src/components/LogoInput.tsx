import { useRef } from 'react'
import { App, Button, Space } from 'antd'
import { DeleteOutlined, UploadOutlined } from '@ant-design/icons'
import { logoTypes, maxLogoBytes } from '../lib/bill'

/** Picks a small PNG, JPEG or WebP logo and keeps it as a data: URL, so bills print it without the internet. */
export function LogoInput({ value, onChange, disabled }: { value?: string | null; onChange?: (v: string | null) => void; disabled?: boolean }) {
  const { message } = App.useApp()
  const input = useRef<HTMLInputElement>(null)

  const pick = (file?: File) => {
    if (!file) return
    if (!logoTypes.includes(file.type)) return void message.error('Choose a PNG, JPEG or WebP picture.')
    if (file.size > maxLogoBytes) return void message.error('The logo must be under 280 KB. A small black-and-white logo prints best.')
    const reader = new FileReader()
    reader.onload = () => onChange?.(String(reader.result))
    reader.readAsDataURL(file)
  }

  return (
    <Space align="center" wrap>
      {value
        ? <img src={value} alt="Shop logo" style={{ height: 56, maxWidth: 160, objectFit: 'contain', border: '1px solid #eee', padding: 4, background: '#fff' }} />
        : <span style={{ color: '#999' }}>No logo</span>}
      <Button icon={<UploadOutlined />} disabled={disabled} onClick={() => input.current?.click()}>{value ? 'Change' : 'Upload logo'}</Button>
      {value && <Button icon={<DeleteOutlined />} disabled={disabled} onClick={() => onChange?.(null)} aria-label="Remove logo" />}
      <input ref={input} type="file" accept={logoTypes.join(',')} style={{ display: 'none' }} onChange={(e) => { pick(e.target.files?.[0]); e.target.value = '' }} />
    </Space>
  )
}
