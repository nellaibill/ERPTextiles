import { Select } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import { qty } from '../lib/format'

export type LotStock = { lotId: number; lotNo: string; shade?: string; barcode: string; quantity: number; receivedOn: string }

/** Picks a roll / lot that still has stock at the location. */
export function LotSelect({ variantId, locationId, value, onChange, uom, style }: {
  variantId?: number; locationId?: number; value?: number | null; onChange?: (lotId: number, lot?: LotStock) => void; uom?: string; style?: React.CSSProperties
}) {
  const { data, isFetching } = useQuery({
    queryKey: ['lots', variantId, locationId],
    queryFn: () => api.get<LotStock[]>('/inventory/lots', { variantId, locationId }),
    enabled: !!variantId && !!locationId,
  })
  return (
    <Select
      size="small"
      loading={isFetching}
      value={value ?? undefined}
      placeholder="Roll / lot"
      style={{ width: 170, ...style }}
      popupMatchSelectWidth={280}
      onChange={(id) => onChange?.(id, data?.find((l) => l.lotId === id))}
      options={(data ?? []).map((l) => ({
        value: l.lotId,
        label: `${l.lotNo}${l.shade ? ` (${l.shade})` : ''} · ${qty(l.quantity)} ${uom ?? ''}`,
      }))}
    />
  )
}
