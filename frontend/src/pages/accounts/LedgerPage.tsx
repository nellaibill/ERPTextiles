import { useSearchParams } from 'react-router'
import { ReportView } from '../reports/ReportView'

/** Ledger statement (cash book, bank book, party ledger). ?accountId= or ?partyId= opens it straight away. */
export function LedgerPage() {
  const [params] = useSearchParams()
  const accountId = Number(params.get('accountId')) || undefined
  const partyId = Number(params.get('partyId')) || undefined
  return (
    <ReportView key={`${accountId}-${partyId}`} reportKey="ledger" initial={{ accountId, partyId }} autoRun={!!(accountId || partyId)} />
  )
}
