import type { ReactNode } from 'react'
import { Button, Card, Flex, Progress, Space, Tag, Typography } from 'antd'
import { CheckCircleFilled } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { api } from '../api/client'
import { P, useCan } from '../auth/store'

type Status = { shopDetails: boolean; items: number; stockEntered: boolean; partiesWithBalance: number; users: number; firstBill: boolean }
const numberStyle: React.CSSProperties = {
  display: 'inline-block', width: 22, height: 22, lineHeight: '20px', borderRadius: '50%', border: '1px solid #94a3b8', color: '#475569', fontSize: 12,
}

type Step = { title: string; text: string; done: boolean; optional?: boolean; note?: string; actions: { label: string; path: string; perm?: string }[] }

/**
 * The owner's checklist for a shop starting on this software from nothing: shop details, items, the stock on the
 * shelves with price tags, opening balances, staff logins, then the first bill. Shown until the first bill is made;
 * after that (and to staff) the fallback shows instead.
 */
export function GettingStarted({ fallback }: { fallback: ReactNode }) {
  const can = useCan()
  const nav = useNavigate()
  const owner = can(P.AdminSettings)
  const { data, isError } = useQuery({
    queryKey: ['getting-started'],
    queryFn: () => api.get<Status>('/admin/getting-started'),
    enabled: owner,
    staleTime: 30_000,
  })
  if (owner && !data && !isError) return null
  if (!owner || !data || data.firstBill) return <>{fallback}</>

  const steps: Step[] = [
    {
      title: "Fill in the shop's details",
      text: 'Name, GSTIN (or the state, if the shop is not GST-registered) and address. They print on every bill, and bills cannot be posted without the GSTIN or state.',
      done: data.shopDetails,
      actions: [{ label: 'Company & settings', path: '/admin/company' }],
    },
    {
      title: 'Add the items you sell',
      text: 'Each item once, with its sizes, colours and prices; every size and colour gets its own barcode. Choosing a category fills in the HSN code and GST from another item of that category. Have a list in Excel? Import it instead.',
      done: data.items > 0,
      note: data.items > 0 ? `${data.items} ${data.items === 1 ? 'item' : 'items'}` : undefined,
      actions: [{ label: 'Items', path: '/masters/items', perm: P.MastersView }, { label: 'Import from Excel', path: '/admin/import' }],
    },
    {
      title: 'Count the stock on the shelves',
      text: 'Enter what is in the shop today as opening stock, at cost. An item not added yet can be added from the same screen with "New item". Then press "Price tags" to print a barcode tag for every piece.',
      done: data.stockEntered,
      actions: [{ label: 'Opening stock', path: '/inventory/journals/Opening/new', perm: P.InventoryEdit }],
    },
    {
      title: 'Opening balances',
      text: 'What each customer owes the shop, and what the shop owes each supplier, on the day you start. Skip this if nobody owes anything.',
      done: data.partiesWithBalance > 0,
      optional: true,
      actions: [{ label: 'Customers & suppliers', path: '/masters/parties', perm: P.MastersView }],
    },
    {
      title: 'Logins for staff',
      text: 'One login for each person who bills, so you can see who made each bill. Counter staff get the Cashier role.',
      done: data.users > 1,
      optional: true,
      actions: [{ label: 'Users', path: '/admin/users', perm: P.AdminUsers }],
    },
    {
      title: 'Make the first bill',
      text: 'At the counter, scan a price tag or search for the item. This list goes away after the first bill.',
      done: false,
      actions: [{ label: 'Counter billing', path: '/pos', perm: P.PosBill }],
    },
  ]
  const done = steps.filter((s) => s.done).length

  return (
    <Card
      style={{ marginBottom: 16 }}
      title="Getting started"
      extra={
        <Space>
          <Typography.Text type="secondary">{done} of {steps.length} done</Typography.Text>
          <Progress type="circle" percent={Math.round((done / steps.length) * 100)} size={28} showInfo={false} />
        </Space>
      }
    >
      <Flex vertical gap={14}>
        {steps.map((s, i) => (
          <Flex key={s.title} gap={12} align="flex-start" wrap>
            <div style={{ width: 26, flex: 'none', textAlign: 'center' }}>
              {s.done
                ? <CheckCircleFilled style={{ color: '#389e0d', fontSize: 22 }} aria-label="Done" />
                : <span style={numberStyle}>{i + 1}</span>}
            </div>
            <div style={{ flex: '1 1 320px', minWidth: 0 }}>
              <Space size={6} wrap>
                <Typography.Text strong type={s.done ? 'secondary' : undefined}>{s.title}</Typography.Text>
                {s.optional && !s.done && <Tag>If needed</Tag>}
                {s.note && <Tag color="green">{s.note}</Tag>}
              </Space>
              {!s.done && <Typography.Paragraph type="secondary" style={{ margin: '2px 0 0', fontSize: 13 }}>{s.text}</Typography.Paragraph>}
            </div>
            <Space wrap>
              {s.actions.filter((a) => !a.perm || can(a.perm)).map((a, j) => (
                <Button key={a.path} size="small" type={!s.done && j === 0 ? 'primary' : 'default'} ghost={!s.done && j === 0} onClick={() => nav(a.path)}>
                  {a.label}
                </Button>
              ))}
            </Space>
          </Flex>
        ))}
      </Flex>
    </Card>
  )
}
