import { lazy, type ComponentType } from 'react'
import { App as AntApp, ConfigProvider } from 'antd'
import enGB from 'antd/locale/en_GB'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createBrowserRouter, RouterProvider } from 'react-router'
import LoginPage from './auth/LoginPage'
import { AppLayout } from './layout/AppLayout'

/** Lazy-loads a named export so each module's screens load only when opened. */
function page<M>(loader: () => Promise<M>, name: keyof M) {
  return lazy(() => loader().then((m) => ({ default: m[name] as ComponentType })))
}

const admin = () => import('./pages/admin/AdminPages')
const company = () => import('./pages/admin/CompanyPage')
const dashboard = () => import('./pages/DashboardPage')
const masters = () => import('./pages/masters/SimpleMasters')
const items = () => import('./pages/masters/ItemsPage')
const taxPrice = () => import('./pages/masters/TaxAndPricePages')
const labels = () => import('./pages/inventory/LabelsPage')

/** Every screen in the app. The menu shows an entry only when its path is listed here. */
export const routes: { path: string; Component: ComponentType }[] = [
  { path: '/', Component: page(dashboard, 'DashboardPage') },
  // Phase 1: setup & masters
  { path: '/masters/items', Component: page(items, 'ItemsPage') },
  { path: '/masters/categories', Component: page(masters, 'CategoriesPage') },
  { path: '/masters/brands', Component: page(masters, 'BrandsPage') },
  { path: '/masters/uoms', Component: page(masters, 'UomsPage') },
  { path: '/masters/tax-groups', Component: page(taxPrice, 'TaxGroupsPage') },
  { path: '/masters/parties', Component: page(masters, 'PartiesPage') },
  { path: '/masters/agents', Component: page(masters, 'AgentsPage') },
  { path: '/masters/salesmen', Component: page(masters, 'SalesmenPage') },
  { path: '/masters/price-lists', Component: page(taxPrice, 'PriceListsPage') },
  { path: '/inventory/labels', Component: page(labels, 'LabelsPage') },
  { path: '/admin/company', Component: page(company, 'CompanyPage') },
  { path: '/admin/branches', Component: page(masters, 'BranchesPage') },
  { path: '/admin/locations', Component: page(masters, 'LocationsPage') },
  // Phase 4: sales counter
  { path: '/pos', Component: page(() => import('./pages/pos/PosPage'), 'PosPage') },
  { path: '/pos/returns', Component: page(() => import('./pages/pos/PosReturnsPage'), 'PosReturnsPage') },
  { path: '/pos/shifts', Component: page(() => import('./pages/pos/ShiftsPage'), 'ShiftsPage') },
  { path: '/admin/terminals', Component: page(() => import('./pages/pos/TerminalsPage'), 'TerminalsPage') },
  // Phase 3 and 5: purchase and wholesale documents
  { path: '/docs/:type', Component: page(() => import('./pages/docs/DocumentsPage'), 'DocumentsPage') },
  { path: '/docs/:type/:id', Component: page(() => import('./pages/docs/DocumentsPage'), 'DocumentsPage') },
  // Phase 6: accounts and the report viewer
  { path: '/accounts/vouchers', Component: page(() => import('./pages/accounts/VouchersPage'), 'VouchersPage') },
  { path: '/accounts/ledger', Component: page(() => import('./pages/accounts/LedgerPage'), 'LedgerPage') },
  { path: '/accounts/reminders', Component: page(() => import('./pages/accounts/RemindersPage'), 'RemindersPage') },
  { path: '/accounts/bank-reco', Component: page(() => import('./pages/accounts/BooksPages'), 'BankRecoPage') },
  { path: '/accounts/fixed-assets', Component: page(() => import('./pages/accounts/BooksPages'), 'FixedAssetsPage') },
  { path: '/accounts/chart', Component: page(() => import('./pages/accounts/ChartPage'), 'ChartPage') },
  { path: '/reports', Component: page(() => import('./pages/reports/ReportsPage'), 'ReportsPage') },
  { path: '/reports/:key', Component: page(() => import('./pages/reports/ReportsPage'), 'ReportsPage') },
  // Phase 2: inventory
  { path: '/inventory/stock', Component: page(() => import('./pages/inventory/StockPage'), 'StockPage') },
  { path: '/inventory/journals/:kind', Component: page(() => import('./pages/inventory/JournalsPage'), 'JournalsPage') },
  { path: '/inventory/journals/:kind/:id', Component: page(() => import('./pages/inventory/JournalsPage'), 'JournalsPage') },
  // Phase 0: administration
  { path: '/admin/users', Component: page(admin, 'UsersPage') },
  { path: '/admin/roles', Component: page(admin, 'RolesPage') },
  { path: '/admin/number-series', Component: page(admin, 'NumberSeriesPage') },
  { path: '/admin/financial-years', Component: page(admin, 'FinancialYearsPage') },
  { path: '/admin/audit', Component: page(admin, 'AuditPage') },
  // Phase 8: data import
  { path: '/admin/import', Component: page(() => import('./pages/admin/ImportPage'), 'ImportPage') },
  { path: '/admin/licence', Component: page(() => import('./pages/admin/LicencePage'), 'LicencePage') },
]

const router = createBrowserRouter([
  { path: '/login', Component: LoginPage },
  {
    path: '/',
    element: <AppLayout routePatterns={routes.map((r) => r.path)} />,
    children: routes.map((r) => (r.path === '/' ? { index: true, Component: r.Component } : { path: r.path.slice(1), Component: r.Component })),
  },
])

const queryClient = new QueryClient({
  defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false, staleTime: 15_000 } },
})

export default function App() {
  return (
    <ConfigProvider
      locale={enGB}
      theme={{
        token: { colorPrimary: '#6d28d9', borderRadius: 6, fontSize: 14 },
        components: { Table: { cellPaddingBlockSM: 6 } },
      }}
    >
      <AntApp>
        <QueryClientProvider client={queryClient}>
          <RouterProvider router={router} />
        </QueryClientProvider>
      </AntApp>
    </ConfigProvider>
  )
}
