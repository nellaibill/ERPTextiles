import { useState } from 'react'
import { Alert, Button, Card, Form, Input, Typography } from 'antd'
import { LockOutlined, UserOutlined } from '@ant-design/icons'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { api } from '../api/client'
import { errorText } from '../components/forms'
import { useAuth, type AuthResponse } from './store'

export default function LoginPage() {
  const nav = useNavigate()
  const loc = useLocation()
  const { user, setSession } = useAuth()
  const [error, setError] = useState<string>()
  const [loading, setLoading] = useState(false)

  if (user) return <Navigate to="/" replace />

  const submit = async (v: { username: string; password: string }) => {
    setLoading(true)
    setError(undefined)
    try {
      setSession(await api.post<AuthResponse>('/auth/login', v))
      nav((loc.state as { from?: string })?.from ?? '/', { replace: true })
    } catch (e) {
      setError(errorText(e))
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="login-bg">
      <Card style={{ width: 360 }}>
        <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
          Textile ERP
        </Typography.Title>
        <Typography.Paragraph type="secondary">Sign in to continue</Typography.Paragraph>
        {error && <Alert type="error" title={error} showIcon style={{ marginBottom: 16 }} />}
        <Form layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item name="username" label="Username" rules={[{ required: true }]}>
            <Input prefix={<UserOutlined />} autoFocus autoComplete="username" />
          </Form.Item>
          <Form.Item name="password" label="Password" rules={[{ required: true }]}>
            <Input.Password prefix={<LockOutlined />} autoComplete="current-password" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={loading}>
            Sign in
          </Button>
        </Form>
      </Card>
    </div>
  )
}

/** Shown when an admin has set a temporary password: the user must choose their own before continuing. */
export function ChangePasswordForm({ onDone, forced }: { onDone: () => void; forced?: boolean }) {
  const [error, setError] = useState<string>()
  const [loading, setLoading] = useState(false)
  const { user, setUser } = useAuth()

  const submit = async (v: { currentPassword: string; newPassword: string }) => {
    setLoading(true)
    setError(undefined)
    try {
      await api.post('/auth/change-password', { currentPassword: v.currentPassword, newPassword: v.newPassword })
      if (user) setUser({ ...user, mustChangePassword: false })
      onDone()
    } catch (e) {
      setError(errorText(e))
    } finally {
      setLoading(false)
    }
  }

  return (
    <Form layout="vertical" onFinish={submit} requiredMark={false}>
      {forced && <Alert type="info" showIcon title="Please choose a new password before you continue." style={{ marginBottom: 16 }} />}
      {error && <Alert type="error" title={error} showIcon style={{ marginBottom: 16 }} />}
      <Form.Item name="currentPassword" label="Current password" rules={[{ required: true }]}>
        <Input.Password autoComplete="current-password" />
      </Form.Item>
      <Form.Item name="newPassword" label="New password" extra="At least 8 characters, with letters and numbers." rules={[{ required: true, min: 8 }]}>
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Form.Item
        name="confirm"
        label="Confirm new password"
        dependencies={['newPassword']}
        rules={[
          { required: true },
          ({ getFieldValue }) => ({
            validator: (_, v) => (v === getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('The passwords do not match'))),
          }),
        ]}
      >
        <Input.Password autoComplete="new-password" />
      </Form.Item>
      <Button type="primary" htmlType="submit" loading={loading} block>
        Change password
      </Button>
    </Form>
  )
}
