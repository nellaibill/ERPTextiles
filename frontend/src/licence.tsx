import { Alert } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { api } from './api/client'
import { useAuth } from './auth/store'

/** What the server says this installation may use (Settings → Licence, the banner and the menu). */
export type Licence = {
  status: 'Development' | 'Trial' | 'TrialOver' | 'Active' | 'Expiring' | 'Grace' | 'Expired' | 'WrongMachine' | 'WrongMachineOver'
  edition: string
  editionName: string
  plan: string
  planKind?: 'one-time' | 'yearly' | null
  licenceId?: string | null
  customer?: string | null
  shop?: string | null
  town?: string | null
  issued?: string | null
  ends?: string | null
  graceEnds?: string | null
  daysLeft?: number | null
  supportUntil?: string | null
  readOnly: boolean
  readOnlyReason?: string | null
  loginsAllowed?: number | null
  loginsUsed?: number | null
  devicesAllowed?: number | null
  devicesInUse: number
  branchesAllowed?: number | null
  branchesUsed?: number | null
  machineCode: string
  licensedMachine?: string | null
  supportPhone: string
  problem?: string | null
  banner?: { level: 'info' | 'warning' | 'error'; text: string } | null
  features: string[]
  catalogue: { key: string; name: string; plan: string; enabled: boolean }[]
}

export function useLicence() {
  const signedIn = useAuth((s) => !!s.user && !s.user.mustChangePassword)
  return useQuery({
    queryKey: ['licence'],
    queryFn: () => api.get<Licence>('/licence'),
    enabled: signedIn,
    staleTime: 5 * 60_000,
    refetchInterval: 30 * 60_000,
  })
}

/**
 * Checks a plan feature. Until the licence has loaded everything counts as on, so a slow answer never hides the
 * counter; the server refuses anything the plan really doesn't include.
 */
export function useFeature() {
  const { data } = useLicence()
  return (feature?: string) => !feature || !data || data.features.includes(feature) || data.catalogue.every((f) => f.key !== feature)
}

/** Plan features of the menu's screens (Silver / Gold / Platinum, pricing plan section 4). */
export const pathFeatures: Record<string, string> = {
  '/docs/SalesOrder': 'wholesale',
  '/docs/DeliveryChallan': 'wholesale',
  '/docs/PurchaseOrder': 'purchase-orders',
  '/docs/GoodsReceipt': 'purchase-orders',
  '/accounts/vouchers': 'accounts',
  '/accounts/bank-reco': 'accounts',
  '/accounts/fixed-assets': 'accounts',
  '/accounts/chart': 'accounts',
  '/masters/agents': 'agents',
  '/masters/price-lists': 'wholesale',
}

/** Reports in a higher plan. */
export const reportFeatures: Record<string, string> = {
  'trial-balance': 'accounts',
  'profit-loss': 'accounts',
  'balance-sheet': 'accounts',
  'day-book': 'accounts',
  tds: 'accounts',
  'stock-aging': 'stock-ageing',
  'salesman-performance': 'salesman-incentive',
  'agent-commission': 'agents',
  'bill-profit': 'bill-profit',
}

/** The warning above every screen: trial, plan ending, grace period, read-only, licence for another computer. */
export function LicenceBanner() {
  const { data } = useLicence()
  if (!data?.banner) return null
  return (
    <Alert
      type={data.banner.level}
      showIcon
      banner
      title={data.banner.text}
      style={{ marginBottom: 12 }}
    />
  )
}
