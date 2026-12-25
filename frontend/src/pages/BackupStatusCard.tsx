import { Alert } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import { P, useCan } from '../auth/store'

type BackupStatus = { state: 'hidden' | 'none' | 'failed' | 'old' | 'nocopy' | 'ok'; message: string }

const looks = {
  ok: { type: 'success', title: 'Backup OK' },
  nocopy: { type: 'warning', title: 'Backup has no second copy' },
  old: { type: 'error', title: 'No recent backup' },
  failed: { type: 'error', title: 'Last backup failed' },
  none: { type: 'warning', title: 'Backups are not set up' },
} as const

/**
 * The owner's "last backup" line on the dashboard, from the status that the nightly backup task leaves behind.
 * A backup that stops working shows up here the next morning, not on the day the disk fails.
 */
export function BackupStatusCard() {
  const can = useCan()
  const owner = can(P.AdminSettings)
  const { data } = useQuery({
    queryKey: ['backup-status'],
    queryFn: () => api.get<BackupStatus>('/backup-status'),
    enabled: owner,
    staleTime: 5 * 60_000,
  })
  if (!owner || !data || data.state === 'hidden') return null
  const look = looks[data.state]
  return <Alert showIcon type={look.type} title={look.title} description={data.message} style={{ marginBottom: 16 }} />
}
