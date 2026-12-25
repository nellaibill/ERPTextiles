import { Suspense, useEffect, useMemo, useState } from 'react'
import { Avatar, Button, Dropdown, Layout, Menu, Modal, Select, Space, Spin, Typography } from 'antd'
import { KeyOutlined, LogoutOutlined, MenuFoldOutlined, MenuUnfoldOutlined, UserOutlined } from '@ant-design/icons'
import { matchPath, Navigate, Outlet, useLocation, useNavigate } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'
import { ChangePasswordForm } from '../auth/LoginPage'
import { hasPermission, useAuth, type UserProfile } from '../auth/store'
import { LicenceBanner, pathFeatures, useFeature } from '../licence'
import { menu } from '../menu'

const { Header, Sider, Content } = Layout

export function AppLayout({ routePatterns }: { routePatterns: string[] }) {
  const { user, branchId, refreshToken, setBranch, setUser, clear } = useAuth()
  const nav = useNavigate()
  const loc = useLocation()
  const qc = useQueryClient()
  const [collapsed, setCollapsed] = useState(false)
  const [pwOpen, setPwOpen] = useState(false)

  // The saved profile may be stale (an admin changed this user's role or branches): refresh it once per page load.
  const signedIn = !!user
  useEffect(() => {
    if (signedIn) api.get<UserProfile>('/auth/me').then(setUser).catch(() => undefined)
  }, [signedIn, setUser])

  const has = useFeature()
  // Screens outside the shop's plan (Silver / Gold / Platinum) are left out of the menu.
  const exists = (path: string) => routePatterns.some((p) => matchPath(p, path)) && has(pathFeatures[path])

  const items = useMemo(
    () =>
      menu
        .map((g) => {
          if (g.path) return exists(g.path) && hasPermission(user, g.perm) ? { key: g.path, icon: g.icon, label: g.label } : null
          const children = (g.children ?? [])
            .filter((c) => exists(c.path) && hasPermission(user, c.perm))
            .map((c) => ({ key: c.path, label: c.label }))
          return children.length ? { key: g.key, icon: g.icon, label: g.label, children } : null
        })
        .filter((x) => x !== null),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [user, routePatterns, has],
  )

  if (!user) return <Navigate to="/login" replace state={{ from: loc.pathname }} />

  const selected = menu.flatMap((g) => (g.children ?? []).map((c) => c.path).concat(g.path ?? []))
    .filter((p) => p === '/' ? loc.pathname === '/' : loc.pathname.startsWith(p))
    .sort((a, b) => b.length - a.length)[0]
  const openGroup = menu.find((g) => g.children?.some((c) => c.path === selected))?.key

  const logout = async () => {
    if (refreshToken) await api.post('/auth/logout', { refreshToken }).catch(() => undefined)
    clear()
    qc.clear()
    nav('/login')
  }

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Sider collapsible collapsed={collapsed} trigger={null} width={232} theme="light" className="app-sider">
        <div className="brand">{collapsed ? 'TE' : 'Textile ERP'}</div>
        <Menu
          mode="inline"
          items={items}
          selectedKeys={selected ? [selected] : []}
          defaultOpenKeys={openGroup ? [openGroup] : []}
          onClick={(e) => nav(e.key)}
        />
      </Sider>
      <Layout>
        <Header className="app-header">
          <Button type="text" icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />} onClick={() => setCollapsed(!collapsed)} aria-label="Toggle menu" />
          <Space size="middle">
            {user.branches.length > 1 && (
              <Select
                value={branchId}
                style={{ width: 200 }}
                options={user.branches.map((b) => ({ value: b.id, label: b.name }))}
                onChange={(v) => {
                  setBranch(v)
                  qc.invalidateQueries()
                }}
              />
            )}
            <Dropdown
              menu={{
                items: [
                  { key: 'pw', icon: <KeyOutlined />, label: 'Change password', onClick: () => setPwOpen(true) },
                  { type: 'divider' },
                  { key: 'out', icon: <LogoutOutlined />, label: 'Sign out', onClick: logout },
                ],
              }}
            >
              <Space style={{ cursor: 'pointer' }}>
                <Avatar size="small" icon={<UserOutlined />} />
                <Typography.Text>{user.fullName}</Typography.Text>
                <Typography.Text type="secondary">({user.role})</Typography.Text>
              </Space>
            </Dropdown>
          </Space>
        </Header>
        <Content className="app-content">
          {!user.mustChangePassword && <LicenceBanner />}
          <Suspense fallback={<Spin style={{ display: 'block', margin: 48 }} />}>
            {/* The server refuses everything else until the starting password is changed, so don't load the page yet. */}
            {user.mustChangePassword ? null : <Outlet />}
          </Suspense>
        </Content>
      </Layout>
      <Modal
        title="Change password"
        open={pwOpen || user.mustChangePassword}
        closable={!user.mustChangePassword}
        mask={{ closable: !user.mustChangePassword }}
        keyboard={!user.mustChangePassword}
        onCancel={() => setPwOpen(false)}
        footer={null}
        destroyOnHidden
      >
        <ChangePasswordForm forced={user.mustChangePassword} onDone={() => setPwOpen(false)} />
      </Modal>
    </Layout>
  )
}
