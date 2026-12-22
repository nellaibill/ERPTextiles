import { P } from '../../auth/store'
import { activeTag, CrudPage } from '../../components/CrudPage'

type Terminal = { id: number; code: string; name: string; locationId: number; locationName?: string; isActive: boolean }

/** Billing counters. Each counter's browser chooses which one it is. */
export function TerminalsPage() {
  return (
    <CrudPage<Terminal>
      title="Counters (POS terminals)"
      singular="counter"
      url="/pos/terminals"
      viewPerm={P.PosBill}
      editPerm={P.AdminSettings}
      activeFilter
      defaults={{ isActive: true }}
      columns={[
        { title: 'Code', dataIndex: 'code', width: 100 },
        { title: 'Name', dataIndex: 'name' },
        { title: 'Sells from', dataIndex: 'locationName' },
        { title: 'Status', dataIndex: 'isActive', render: activeTag, width: 100 },
      ]}
      fields={[
        { name: 'code', label: 'Code', required: true, maxLength: 10 },
        { name: 'name', label: 'Name', required: true },
        { name: 'locationId', label: 'Stock location', type: 'entity', url: '/masters/locations', required: true },
        { name: 'isActive', label: 'Active', type: 'switch' },
      ]}
    />
  )
}
