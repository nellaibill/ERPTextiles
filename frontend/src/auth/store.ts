import { create } from 'zustand'
import { persist } from 'zustand/middleware'

export type BranchRef = { id: number; code: string; name: string }
export type UserProfile = {
  id: number
  username: string
  fullName: string
  role: string
  permissions: string[]
  branches: BranchRef[]
  defaultBranchId: number
  mustChangePassword: boolean
}
export type AuthResponse = { accessToken: string; refreshToken: string; expiresAt: string; user: UserProfile }

type AuthState = {
  accessToken?: string
  refreshToken?: string
  user?: UserProfile
  branchId?: number
  setSession: (r: AuthResponse) => void
  setUser: (u: UserProfile) => void
  setBranch: (id: number) => void
  clear: () => void
}

export const useAuth = create<AuthState>()(
  persist(
    (set, get) => ({
      setSession: (r) =>
        set({
          accessToken: r.accessToken,
          refreshToken: r.refreshToken,
          user: r.user,
          branchId: r.user.branches.some((b) => b.id === get().branchId) ? get().branchId : r.user.defaultBranchId,
        }),
      setUser: (user) => set({ user }),
      setBranch: (branchId) => set({ branchId }),
      clear: () => set({ accessToken: undefined, refreshToken: undefined, user: undefined }),
    }),
    { name: 'textile-erp-auth' },
  ),
)

export function hasPermission(user: UserProfile | undefined, perm?: string) {
  if (!perm) return true
  if (!user) return false
  return user.permissions.includes('*') || user.permissions.includes(perm)
}

/** Returns a checker: can('Sales.Post'). */
export function useCan() {
  const user = useAuth((s) => s.user)
  return (perm?: string) => hasPermission(user, perm)
}

export const P = {
  AdminUsers: 'Admin.Users',
  AdminRoles: 'Admin.Roles',
  AdminSettings: 'Admin.Settings',
  AdminAudit: 'Admin.Audit',
  MastersView: 'Masters.View',
  MastersEdit: 'Masters.Edit',
  InventoryView: 'Inventory.View',
  InventoryEdit: 'Inventory.Edit',
  InventoryPost: 'Inventory.Post',
  PurchaseView: 'Purchase.View',
  PurchaseEdit: 'Purchase.Edit',
  PurchasePost: 'Purchase.Post',
  PurchaseCancel: 'Purchase.Cancel',
  SalesView: 'Sales.View',
  SalesEdit: 'Sales.Edit',
  SalesPost: 'Sales.Post',
  SalesCancel: 'Sales.Cancel',
  SalesCreditOverride: 'Sales.CreditOverride',
  PosBill: 'Pos.Bill',
  PosDiscount: 'Pos.Discount',
  PosReturn: 'Pos.Return',
  PosShift: 'Pos.Shift',
  AccountsView: 'Accounts.View',
  AccountsEdit: 'Accounts.Edit',
  AccountsPost: 'Accounts.Post',
  ReportsView: 'Reports.View',
  ReportsFinancial: 'Reports.Financial',
} as const
