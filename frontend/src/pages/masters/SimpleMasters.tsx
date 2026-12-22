import { Tag } from 'antd'
import { P } from '../../auth/store'
import { activeTag, CrudPage } from '../../components/CrudPage'
import { money } from '../../lib/format'
import { stateName, stateOptions } from '../../lib/states'

const perms = { viewPerm: P.MastersView, editPerm: P.MastersEdit }

type Category = { id: number; name: string; parentId?: number; parentName?: string; isActive: boolean }
export function CategoriesPage() {
  return (
    <CrudPage<Category>
      title="Categories"
      singular="category"
      url="/masters/categories"
      {...perms}
      activeFilter
      defaults={{ isActive: true }}
      columns={[
        { title: 'Category', dataIndex: 'name' },
        { title: 'Parent', dataIndex: 'parentName' },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 100 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true },
        { name: 'parentId', label: 'Parent category', type: 'entity', url: '/masters/categories' },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Brand = { id: number; name: string; isActive: boolean }
export function BrandsPage() {
  return (
    <CrudPage<Brand>
      title="Brands"
      url="/masters/brands"
      {...perms}
      activeFilter
      defaults={{ isActive: true }}
      columns={[
        { title: 'Brand', dataIndex: 'name' },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 100 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Uom = { id: number; code: string; name: string; decimalPlaces: number; gstUqc: string; isActive: boolean }
export function UomsPage() {
  return (
    <CrudPage<Uom>
      title="Units of measure"
      singular="unit of measure"
      url="/masters/uoms"
      {...perms}
      defaults={{ isActive: true, decimalPlaces: 0, gstUqc: 'PCS' }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 100 },
        { title: 'Name', dataIndex: 'name' },
        { title: 'Decimals', dataIndex: 'decimalPlaces', width: 100 },
        { title: 'GST UQC', dataIndex: 'gstUqc', width: 100 },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 10 },
        { name: 'name', label: 'Name', required: true },
        { name: 'decimalPlaces', label: 'Decimal places', type: 'number', min: 0, precision: 0, extra: '2 for meters, 0 for pieces.' },
        { name: 'gstUqc', label: 'GST unit code (UQC)', required: true, extra: 'Used in the GST HSN summary: MTR, PCS, NOS, SET, PRS, KGS, BOX.' },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Agent = { id: number; name: string; phone?: string; commissionPercent: number; isActive: boolean }
export function AgentsPage() {
  return (
    <CrudPage<Agent>
      title="Agents"
      url="/masters/agents"
      {...perms}
      activeFilter
      defaults={{ isActive: true, commissionPercent: 0 }}
      columns={[
        { title: 'Agent / broker', dataIndex: 'name' },
        { title: 'Phone', dataIndex: 'phone' },
        { title: 'Commission %', dataIndex: 'commissionPercent', width: 130 },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 100 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true },
        { name: 'phone', label: 'Phone' },
        { name: 'commissionPercent', label: 'Commission %', type: 'number', min: 0, precision: 2 },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Salesman = { id: number; code: string; name: string; phone?: string; incentivePercent: number; isActive: boolean }
export function SalesmenPage() {
  return (
    <CrudPage<Salesman>
      title="Salesmen"
      singular="salesman"
      url="/masters/salesmen"
      {...perms}
      activeFilter
      defaults={{ isActive: true, incentivePercent: 0 }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 90 },
        { title: 'Name', dataIndex: 'name' },
        { title: 'Phone', dataIndex: 'phone' },
        { title: 'Incentive %', dataIndex: 'incentivePercent', width: 120 },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 100 },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 10, extra: 'Short code typed at the counter, e.g. S01.' },
        { name: 'name', label: 'Name', required: true },
        { name: 'phone', label: 'Phone' },
        { name: 'incentivePercent', label: 'Incentive % on sales', type: 'number', min: 0, precision: 2 },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Party = {
  id: number; code: string; name: string; type: string; gstin?: string; stateCode: string; city?: string; phone?: string
  creditLimit: number; creditDays: number; agentName?: string; isActive: boolean
}
export function PartiesPage() {
  return (
    <CrudPage<Party>
      title="Customers & suppliers"
      singular="customer / supplier"
      url="/masters/parties"
      {...perms}
      activeFilter
      modalWidth={820}
      defaults={{ isActive: true, type: 'Customer', creditLimit: 0, creditDays: 0, openingBalance: 0 }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 90 },
        { title: 'Name', dataIndex: 'name' },
        { title: 'Type', dataIndex: 'type', width: 100, render: (t: string) => <Tag color={t === 'Supplier' ? 'orange' : t === 'Both' ? 'purple' : 'blue'}>{t}</Tag> },
        { title: 'GSTIN', dataIndex: 'gstin', width: 170 },
        { title: 'State', dataIndex: 'stateCode', render: (c: string) => stateName(c) },
        { title: 'City', dataIndex: 'city' },
        { title: 'Phone', dataIndex: 'phone' },
        { title: 'Credit limit', dataIndex: 'creditLimit', align: 'right', render: money },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={[
        { name: 'name', label: 'Name', required: true },
        { name: 'code', label: 'Code', extra: 'Leave blank to number automatically.' },
        { name: 'type', label: 'Type', type: 'select', required: true, options: [
          { value: 'Customer', label: 'Customer' }, { value: 'Supplier', label: 'Supplier' }, { value: 'Both', label: 'Customer and supplier' }] },
        { name: 'gstin', label: 'GSTIN', extra: 'State and PAN are taken from the GSTIN when left blank.' },
        { name: 'stateCode', label: 'State', type: 'select', options: stateOptions },
        { name: 'pan', label: 'PAN' },
        { name: 'address', label: 'Address', type: 'textarea', span: 24 },
        { name: 'city', label: 'City' },
        { name: 'pincode', label: 'PIN code' },
        { name: 'phone', label: 'Phone' },
        { name: 'email', label: 'Email' },
        { name: 'contactPerson', label: 'Contact person' },
        { name: 'agentId', label: 'Agent / broker', type: 'entity', url: '/masters/agents' },
        { name: 'priceListId', label: 'Price list', type: 'entity', url: '/masters/price-lists' },
        { name: 'creditLimit', label: 'Credit limit', type: 'money', extra: '0 means no limit.' },
        { name: 'creditDays', label: 'Credit days', type: 'number', min: 0, precision: 0 },
        { name: 'openingBalance', label: 'Opening balance', type: 'number', precision: 2, extra: 'Positive if they owe you, negative if you owe them.' },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Branch = { id: number; code: string; name: string; city?: string; stateCode: string; gstin?: string; isActive: boolean }
export function BranchesPage() {
  return (
    <CrudPage<Branch>
      title="Branches"
      singular="branch"
      url="/masters/branches"
      viewPerm={P.AdminSettings}
      editPerm={P.AdminSettings}
      defaults={{ isActive: true }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 90 },
        { title: 'Branch', dataIndex: 'name' },
        { title: 'City', dataIndex: 'city' },
        { title: 'State', dataIndex: 'stateCode', render: (c: string) => stateName(c) },
        { title: 'GSTIN', dataIndex: 'gstin' },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 10 },
        { name: 'name', label: 'Name', required: true },
        { name: 'stateCode', label: 'State', type: 'select', options: stateOptions },
        { name: 'gstin', label: 'GSTIN' },
        { name: 'address', label: 'Address', type: 'textarea', span: 24 },
        { name: 'city', label: 'City' },
        { name: 'phone', label: 'Phone' },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}

type Location = { id: number; branchId: number; branchName?: string; code: string; name: string; type: string; isActive: boolean }
export function LocationsPage() {
  return (
    <CrudPage<Location>
      title="Locations"
      url="/masters/locations"
      viewPerm={P.AdminSettings}
      editPerm={P.AdminSettings}
      defaults={{ isActive: true, type: 'Showroom', branchId: 1 }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 120 },
        { title: 'Location', dataIndex: 'name' },
        { title: 'Type', dataIndex: 'type' },
        { title: 'Branch', dataIndex: 'branchName' },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 90 },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 20 },
        { name: 'name', label: 'Name', required: true },
        { name: 'type', label: 'Type', type: 'select', required: true, options: [{ value: 'Showroom', label: 'Showroom' }, { value: 'Godown', label: 'Godown' }] },
        { name: 'branchId', label: 'Branch', type: 'entity', url: '/masters/branches', required: true },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}
