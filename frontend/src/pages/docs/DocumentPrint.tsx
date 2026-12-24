import { useState } from 'react'
import { Modal, Radio, Space } from 'antd'
import { PrintPortal } from '../../components/PrintPortal'
import { UpiQr } from '../../components/UpiQr'
import { amountDue, billOptions } from '../../lib/bill'
import { stateName } from '../../lib/states'
import { amountInWords, date, money, qty } from '../../lib/format'
import { useCompany, type Company } from '../admin/CompanyPage'
import { docMeta, type TradeDoc } from './docMeta'

export type PaperSize = 'A4' | 'A5'

/** A GST invoice / order / challan laid out for A4 or A5 paper. */
export function DocumentPrint({ doc, company, size }: { doc: TradeDoc; company?: Company; size: PaperSize }) {
  const meta = docMeta[doc.type]
  const isInvoice = doc.type === 'SalesInvoice' || doc.type === 'SalesReturn' || doc.type === 'PurchaseReturn'
  const showDiscount = doc.lines.some((l) => l.discountAmount > 0 || l.discountPercent > 0)
  const igst = doc.isInterState
  const o = billOptions(company)
  const showCode = o.itemCode && doc.lines.some((l) => l.sku)
  const showEmp = o.salesman && !meta.purchase && doc.lines.some((l) => l.salesmanCode)
  // HSN stays on tax invoices whatever the switch says: GST rules ask for it there.
  const showHsn = o.hsn || isInvoice
  const due = meta.purchase ? 0 : amountDue(doc)
  const labelCols = 1 + (showCode ? 1 : 0) + (showHsn ? 1 : 0) + (showEmp ? 1 : 0)

  // HSN-wise tax summary, as GST rules expect on a tax invoice.
  const hsn = new Map<string, { hsn: string; rate: number; taxable: number; cgst: number; sgst: number; igst: number }>()
  for (const l of doc.lines) {
    const k = `${l.hsnCode}|${l.taxRate}`
    const row = hsn.get(k) ?? { hsn: l.hsnCode ?? '', rate: l.taxRate, taxable: 0, cgst: 0, sgst: 0, igst: 0 }
    row.taxable += l.taxableAmount
    row.cgst += l.cgst
    row.sgst += l.sgst
    row.igst += l.igst
    hsn.set(k, row)
  }
  const totalQty = doc.lines.reduce((s, l) => s + l.qty, 0)
  const party = meta.purchase ? 'Supplier' : doc.type === 'DeliveryChallan' ? 'Consignee' : 'Bill to'

  return (
    <div className={`inv ${size.toLowerCase()}`}>
      <div className="head">
        <div style={{ display: 'flex', gap: 12, alignItems: 'flex-start' }}>
          {company?.logoDataUrl && <img src={company.logoDataUrl} alt="" style={{ maxHeight: size === 'A4' ? 70 : 52, maxWidth: 140, objectFit: 'contain' }} />}
          <div>
          <h1>{company?.name}</h1>
          {company?.tagline && <div style={{ fontWeight: 600 }}>{company.tagline}</div>}
          {company?.legalName && company.legalName !== company.name && <div>{company.legalName}</div>}
          <div className="muted">{[company?.address, company?.city, company?.pincode].filter(Boolean).join(', ')}</div>
          <div className="muted">{[company?.phone && `Ph: ${company.phone}`, company?.email].filter(Boolean).join(' · ')}</div>
          {company?.gstin && <div><b>GSTIN: {company.gstin}</b> · State: {company.stateName || stateName(company.stateCode)} ({company.stateCode})</div>}
          </div>
        </div>
        <div>
          <div className="title">{meta.printTitle}</div>
          {doc.status === 'Cancelled' && <div className="title" style={{ color: '#c00' }}>CANCELLED</div>}
          {doc.status === 'Draft' && <div className="title" style={{ color: '#999' }}>DRAFT</div>}
          {isInvoice && <div style={{ textAlign: 'right' }} className="muted">{company?.billCopyLabel || 'Original for recipient'}</div>}
        </div>
      </div>

      <div className="boxes">
        <div>
          <div className="muted">{party}</div>
          <div style={{ fontWeight: 700, fontSize: '1.15em' }}>{doc.partyName}</div>
          {doc.partyAddress && <div>{doc.partyAddress}</div>}
          {doc.partyPhone && <div>Ph: {doc.partyPhone}</div>}
          {doc.partyGstin && <div><b>GSTIN: {doc.partyGstin}</b></div>}
          {doc.placeOfSupply && <div>Place of supply: {stateName(doc.placeOfSupply)} ({doc.placeOfSupply})</div>}
        </div>
        <div>
          <table className="totals">
            <tbody>
              <tr><td>{meta.printTitle} no.</td><td className="r"><b>{doc.docNo ?? '—'}</b></td></tr>
              <tr><td>Date</td><td className="r">{date(doc.date)}</td></tr>
              {doc.reference && <tr><td>{meta.referenceLabel ?? 'Reference'}</td><td className="r">{doc.reference}{doc.referenceDate ? ` dt. ${date(doc.referenceDate)}` : ''}</td></tr>}
              {doc.dueDate && doc.type.endsWith('Invoice') && <tr><td>Due date</td><td className="r">{date(doc.dueDate)}</td></tr>}
              {doc.transport && <tr><td>Transport</td><td className="r">{doc.transport}</td></tr>}
              {doc.vehicleNo && <tr><td>Vehicle no.</td><td className="r">{doc.vehicleNo}</td></tr>}
              {doc.lrNo && <tr><td>LR no.</td><td className="r">{doc.lrNo}</td></tr>}
              {doc.ewayBillNo && <tr><td>E-way bill no.</td><td className="r"><b>{doc.ewayBillNo}</b>{doc.ewayBillDate ? ` dt. ${date(doc.ewayBillDate)}` : ''}</td></tr>}
              {o.salesman && !meta.purchase && doc.salesmanName && <tr><td>Salesman</td><td className="r">{doc.salesmanName}</td></tr>}
              {o.biller && doc.billedBy && <tr><td>Billed by</td><td className="r">{doc.billedBy}</td></tr>}
            </tbody>
          </table>
        </div>
      </div>

      <table className="lines">
        <thead>
          <tr>
            <th className="c" style={{ width: 24 }}>#</th>
            <th>Description</th>
            {showCode && <th>Code</th>}
            {showHsn && <th className="c">HSN</th>}
            {showEmp && <th className="c">EMP</th>}
            <th className="r">Qty</th>
            <th className="r">Rate</th>
            {showDiscount && <th className="r">Disc.</th>}
            <th className="r">Taxable</th>
            <th className="r">GST %</th>
            <th className="r">Amount</th>
          </tr>
        </thead>
        <tbody>
          {doc.lines.map((l, i) => (
            <tr key={l.key ?? i}>
              <td className="c">{i + 1}</td>
              <td>
                {l.description}
                {(l.lotNo || l.newLotNo) && <span className="muted"> · Lot {l.lotNo ?? l.newLotNo}{l.shade ? ` / ${l.shade}` : ''}</span>}
                {o.lineTax && l.taxRate > 0 && (
                  <div className="muted" style={{ fontSize: '0.85em' }}>
                    {igst ? `IGST ${money(l.igst)}` : `CGST ${money(l.cgst)} · SGST ${money(l.sgst)}`}
                  </div>
                )}
              </td>
              {showCode && <td>{l.sku}</td>}
              {showHsn && <td className="c">{l.hsnCode}</td>}
              {showEmp && <td className="c">{l.salesmanCode}</td>}
              <td className="r">{qty(l.qty)} {l.uom}</td>
              <td className="r">{money(l.rate)}</td>
              {showDiscount && <td className="r">{l.discountAmount ? money(l.discountAmount) : ''}</td>}
              <td className="r">{money(l.taxableAmount)}</td>
              <td className="r">{l.taxRate}</td>
              <td className="r">{money(l.lineTotal)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <td colSpan={labelCols + 1} className="r">Total</td>
            <td className="r">{qty(totalQty)}</td>
            <td />
            {showDiscount && <td className="r">{money(doc.lineDiscount)}</td>}
            <td className="r">{money(doc.taxableAmount + doc.billDiscount)}</td>
            <td />
            <td className="r">{money(doc.lines.reduce((s, l) => s + l.lineTotal, 0))}</td>
          </tr>
        </tfoot>
      </table>

      <table>
        <thead>
          <tr>
            <th>HSN / SAC</th>
            <th className="r">Taxable value</th>
            {igst ? <th className="r">IGST</th> : <><th className="r">CGST</th><th className="r">SGST</th></>}
            <th className="r">Total tax</th>
          </tr>
        </thead>
        <tbody>
          {[...hsn.values()].map((h) => (
            <tr key={`${h.hsn}|${h.rate}`}>
              <td>{h.hsn} @ {h.rate}%</td>
              <td className="r">{money(h.taxable)}</td>
              {igst ? <td className="r">{money(h.igst)}</td> : <><td className="r">{money(h.cgst)} ({h.rate / 2}%)</td><td className="r">{money(h.sgst)} ({h.rate / 2}%)</td></>}
              <td className="r">{money(h.cgst + h.sgst + h.igst)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <div className="foot">
        <div>
          <div className="muted">Amount in words</div>
          <div style={{ fontWeight: 600 }}>{amountInWords(doc.netAmount)}</div>
          {o.inclusiveNote && doc.priceIncludesTax && <div className="muted">Prices include GST.</div>}
          {doc.loyaltyBalance !== null && doc.loyaltyBalance !== undefined && (
            <div>
              Loyalty points: {[doc.loyaltyEarned ? `earned ${doc.loyaltyEarned}` : '', doc.loyaltyRedeemed ? `used ${doc.loyaltyRedeemed}` : '', `balance ${doc.loyaltyBalance}`]
                .filter(Boolean).join(' · ')}
            </div>
          )}
          {doc.remarks && <div style={{ marginTop: 4 }}>Remarks: {doc.remarks}</div>}
          {!meta.purchase && company?.bankDetails && (
            <div style={{ marginTop: 6, whiteSpace: 'pre-line' }}><span className="muted">Bank details</span><br />{company.bankDetails}</div>
          )}
          {company?.upiId && due > 0 && (
            <div style={{ marginTop: 6, display: 'flex', gap: 8, alignItems: 'center' }}>
              <UpiQr upiId={company.upiId} payee={company.name} amount={due} note={doc.docNo} size={size === 'A4' ? 96 : 80} />
              <div><b>Scan to pay ₹ {money(due)}</b><div className="muted">UPI: {company.upiId}</div></div>
            </div>
          )}
        </div>
        <div>
          <table className="totals">
            <tbody>
              {doc.billDiscount > 0 && <tr><td>Bill discount</td><td className="r">− {money(doc.billDiscount)}</td></tr>}
              <tr><td>Taxable value</td><td className="r">{money(doc.taxableAmount)}</td></tr>
              {igst ? <tr><td>IGST</td><td className="r">{money(doc.igst)}</td></tr>
                : <><tr><td>CGST</td><td className="r">{money(doc.cgst)}</td></tr><tr><td>SGST</td><td className="r">{money(doc.sgst)}</td></tr></>}
              {doc.otherCharges !== 0 && <tr><td>Freight / other charges</td><td className="r">{money(doc.otherCharges)}</td></tr>}
              {doc.roundOff !== 0 && <tr><td>Round off</td><td className="r">{money(doc.roundOff)}</td></tr>}
              <tr className="net"><td>Total</td><td className="r">₹ {money(doc.netAmount)}</td></tr>
            </tbody>
          </table>
        </div>
      </div>

      <div className="sign">
        <div className="muted" style={{ whiteSpace: 'pre-line', maxWidth: '60%' }}>
          {!meta.purchase && (company?.invoiceFooter || 'Goods once sold will not be taken back or exchanged without the bill.')}
          {doc.type === 'DeliveryChallan' && <div>Received the above goods in good condition. Receiver's signature: ____________</div>}
        </div>
        <div style={{ textAlign: 'right' }}>
          For <b>{company?.name}</b>
          <div style={{ marginTop: 34 }}>Authorised signatory</div>
        </div>
      </div>
    </div>
  )
}

const sizeKey = 'textile-erp-paper'

/** Print preview with paper-size choice. */
export function PrintModal({ doc, open, onClose }: { doc: TradeDoc; open: boolean; onClose: () => void }) {
  const { data: company } = useCompany()
  const [size, setSize] = useState<PaperSize>(() => (localStorage.getItem(sizeKey) as PaperSize) || 'A4')
  const choose = (s: PaperSize) => {
    setSize(s)
    localStorage.setItem(sizeKey, s)
  }
  return (
    <Modal
      title={<Space>Print {docMeta[doc.type].title.toLowerCase()} <Radio.Group size="small" value={size} onChange={(e) => choose(e.target.value)} options={['A4', 'A5']} optionType="button" /></Space>}
      open={open} onCancel={onClose} onOk={() => window.print()} okText="Print" width={size === 'A4' ? 900 : 700} destroyOnHidden
    >
      <div className="inv-preview"><DocumentPrint doc={doc} company={company} size={size} /></div>
      {open && <PrintPortal page={size}><DocumentPrint doc={doc} company={company} size={size} /></PrintPortal>}
    </Modal>
  )
}
