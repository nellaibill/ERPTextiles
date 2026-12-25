import type { ReactNode } from 'react'
import {
  AccountBookOutlined,
  AppstoreOutlined,
  BarChartOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  SettingOutlined,
  ShopOutlined,
  ShoppingCartOutlined,
  ShoppingOutlined,
} from '@ant-design/icons'
import { P } from './auth/store'

export type MenuLeaf = { path: string; label: string; perm?: string }
export type MenuGroup = { key: string; label: string; icon: ReactNode; perm?: string; path?: string; children?: MenuLeaf[] }

/** The navigation tree. Items the user has no permission for are hidden. */
export const menu: MenuGroup[] = [
  { key: 'dashboard', label: 'Dashboard', icon: <DashboardOutlined />, path: '/' },
  {
    key: 'pos',
    label: 'Sales counter',
    icon: <ShopOutlined />,
    children: [
      { path: '/pos', label: 'Billing', perm: P.PosBill },
      { path: '/pos/returns', label: 'Returns & exchange', perm: P.PosReturn },
      { path: '/pos/shifts', label: 'Shifts', perm: P.PosShift },
    ],
  },
  {
    key: 'sales',
    label: 'Sales',
    icon: <ShoppingCartOutlined />,
    children: [
      { path: '/docs/Quotation', label: 'Quotations', perm: P.SalesView },
      { path: '/docs/SalesOrder', label: 'Sales orders', perm: P.SalesView },
      { path: '/docs/DeliveryChallan', label: 'Delivery challans', perm: P.SalesView },
      { path: '/docs/SalesInvoice', label: 'Sales invoices', perm: P.SalesView },
      { path: '/docs/SalesReturn', label: 'Sales returns', perm: P.SalesView },
    ],
  },
  {
    key: 'purchase',
    label: 'Purchase',
    icon: <ShoppingOutlined />,
    children: [
      { path: '/docs/PurchaseOrder', label: 'Purchase orders', perm: P.PurchaseView },
      { path: '/docs/GoodsReceipt', label: 'Goods receipts (GRN)', perm: P.PurchaseView },
      { path: '/docs/PurchaseInvoice', label: 'Purchase invoices', perm: P.PurchaseView },
      { path: '/docs/PurchaseReturn', label: 'Purchase returns', perm: P.PurchaseView },
    ],
  },
  {
    key: 'inventory',
    label: 'Inventory',
    icon: <DatabaseOutlined />,
    children: [
      { path: '/inventory/stock', label: 'Stock enquiry', perm: P.InventoryView },
      { path: '/inventory/journals/Opening', label: 'Opening stock', perm: P.InventoryView },
      { path: '/inventory/journals/Transfer', label: 'Stock transfers', perm: P.InventoryView },
      { path: '/inventory/journals/Adjustment', label: 'Adjustments', perm: P.InventoryView },
      { path: '/inventory/journals/StockCount', label: 'Physical stock count', perm: P.InventoryView },
      { path: '/inventory/labels', label: 'Barcode labels', perm: P.InventoryView },
    ],
  },
  {
    key: 'accounts',
    label: 'Accounts',
    icon: <AccountBookOutlined />,
    children: [
      { path: '/accounts/vouchers', label: 'Vouchers', perm: P.AccountsView },
      { path: '/accounts/ledger', label: 'Ledger statement', perm: P.AccountsView },
      { path: '/accounts/reminders', label: 'Payment reminders', perm: P.AccountsView },
      { path: '/accounts/bank-reco', label: 'Bank reconciliation', perm: P.AccountsView },
      { path: '/accounts/fixed-assets', label: 'Fixed assets', perm: P.AccountsView },
      { path: '/accounts/chart', label: 'Chart of accounts', perm: P.AccountsView },
    ],
  },
  {
    key: 'masters',
    label: 'Masters',
    icon: <AppstoreOutlined />,
    children: [
      { path: '/masters/items', label: 'Items', perm: P.MastersView },
      { path: '/masters/categories', label: 'Categories', perm: P.MastersView },
      { path: '/masters/brands', label: 'Brands', perm: P.MastersView },
      { path: '/masters/uoms', label: 'Units of measure', perm: P.MastersView },
      { path: '/masters/tax-groups', label: 'Tax groups (GST)', perm: P.MastersView },
      { path: '/masters/parties', label: 'Customers & suppliers', perm: P.MastersView },
      { path: '/masters/agents', label: 'Agents / brokers', perm: P.MastersView },
      { path: '/masters/salesmen', label: 'Salesmen', perm: P.MastersView },
      { path: '/masters/price-lists', label: 'Price lists', perm: P.MastersView },
    ],
  },
  { key: 'reports', label: 'Reports', icon: <BarChartOutlined />, path: '/reports', perm: P.ReportsView },
  {
    key: 'admin',
    label: 'Administration',
    icon: <SettingOutlined />,
    children: [
      { path: '/admin/company', label: 'Company & settings', perm: P.AdminSettings },
      { path: '/admin/branches', label: 'Branches', perm: P.AdminSettings },
      { path: '/admin/locations', label: 'Locations', perm: P.AdminSettings },
      { path: '/admin/terminals', label: 'POS terminals', perm: P.AdminSettings },
      { path: '/admin/users', label: 'Users', perm: P.AdminUsers },
      { path: '/admin/roles', label: 'Roles & permissions', perm: P.AdminRoles },
      { path: '/admin/number-series', label: 'Number series', perm: P.AdminSettings },
      { path: '/admin/financial-years', label: 'Financial years', perm: P.AdminSettings },
      { path: '/admin/import', label: 'Import from Excel', perm: P.AdminSettings },
      { path: '/admin/licence', label: 'Licence', perm: P.AdminSettings },
      { path: '/admin/audit', label: 'Audit log', perm: P.AdminAudit },
    ],
  },
]

/** Paths that have a page so far. The menu hides the rest until their phase is built. */
export const builtPaths = new Set<string>()
