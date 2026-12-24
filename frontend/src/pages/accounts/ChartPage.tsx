import { Button, Tag, Tooltip } from 'antd'
import { FileSearchOutlined, LockOutlined } from '@ant-design/icons'
import { useNavigate } from 'react-router'
import { P } from '../../auth/store'
import { CrudPage } from '../../components/CrudPage'
import { money } from '../../lib/format'

export const accountGroups: { group: string; type: string }[] = [
  { group: 'Cash-in-Hand', type: 'Asset' },
  { group: 'Bank Accounts', type: 'Asset' },
  { group: 'Sundry Debtors', type: 'Asset' },
  { group: 'Current Assets', type: 'Asset' },
  { group: 'Fixed Assets', type: 'Asset' },
  { group: 'Sundry Creditors', type: 'Liability' },
  { group: 'Duties & Taxes', type: 'Liability' },
  { group: 'Current Liabilities', type: 'Liability' },
  { group: 'Loans (Liability)', type: 'Liability' },
  { group: 'Capital Account', type: 'Equity' },
  { group: 'Sales Accounts', type: 'Income' },
  { group: 'Indirect Incomes', type: 'Income' },
  { group: 'Purchase Accounts', type: 'Expense' },
  { group: 'Direct Expenses', type: 'Expense' },
  { group: 'Indirect Expenses', type: 'Expense' },
]

export type LedgerAccount = {
  id: number; code: string; name: string; group: string; type: string; openingBalance: number; isSystem: boolean; isActive: boolean; version: number
  depreciationRate?: number | null
}

const typeColor: Record<string, string> = { Asset: 'blue', Liability: 'orange', Equity: 'purple', Income: 'green', Expense: 'red' }

export function ChartPage() {
  const nav = useNavigate()
  return (
    <CrudPage<LedgerAccount>
      title="Chart of accounts"
      singular="account"
      url="/accounts/ledgers"
      editPerm={P.AccountsEdit}
      activeFilter
      defaults={{ isActive: true, openingSide: 'Dr', openingAmount: 0 }}
      toForm={(r) => ({ ...r, openingAmount: Math.abs(r.openingBalance), openingSide: r.openingBalance < 0 ? 'Cr' : 'Dr' })}
      fromForm={(v, row) => ({
        ...row, ...v, id: row?.id ?? 0, version: row?.version ?? 0, type: 'Asset',
        openingBalance: (v.openingSide === 'Cr' ? -1 : 1) * (v.openingAmount ?? 0),
        isSystem: row?.isSystem ?? false,
      })}
      rowActions={(r) => (
        <Tooltip title="Ledger statement">
          <Button size="small" icon={<FileSearchOutlined />} onClick={() => nav(`/accounts/ledger?accountId=${r.id}`)} />
        </Tooltip>
      )}
      canDelete
      columns={[
        { title: 'Code', dataIndex: 'code', width: 150, render: (c: string, r) => <>{c} {r.isSystem && <Tooltip title="Used by automatic postings"><LockOutlined style={{ color: '#999' }} /></Tooltip>}</> },
        { title: 'Name', dataIndex: 'name' },
        { title: 'Group', dataIndex: 'group' },
        { title: 'Type', dataIndex: 'type', width: 100, render: (t: string) => <Tag color={typeColor[t]}>{t}</Tag> },
        {
          title: 'Opening balance', dataIndex: 'openingBalance', align: 'right', width: 160,
          render: (v: number) => (v ? `${money(Math.abs(v))} ${v < 0 ? 'Cr' : 'Dr'}` : ''),
        },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 20, span: 8, extra: 'Short code, e.g. HDFC, RENT' },
        { name: 'name', label: 'Name', required: true, maxLength: 100, span: 16 },
        { name: 'group', label: 'Group', type: 'select', required: true, options: accountGroups.map((g) => ({ value: g.group, label: `${g.group} (${g.type})` })), span: 12 },
        { name: 'openingAmount', label: 'Opening balance', type: 'money', span: 6, extra: 'As on the day you start using the app' },
        { name: 'openingSide', label: 'Dr / Cr', type: 'select', required: true, options: [{ value: 'Dr', label: 'Debit (asset / expense)' }, { value: 'Cr', label: 'Credit (liability / income)' }], span: 6 },
        { name: 'isActive', label: 'Active', type: 'switch', span: 6 },
        {
          name: 'depreciationRate', label: 'Depreciation % a year', type: 'number', min: 0, precision: 2, span: 18,
          extra: 'Fixed Assets group only (written-down value): furniture 10, plant & machinery 15, vehicles 15, computers 40. Leave empty for land.',
        },
      ]}
    />
  )
}
