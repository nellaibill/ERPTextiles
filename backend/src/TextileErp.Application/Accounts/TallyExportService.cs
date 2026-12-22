using System.Globalization;
using System.Text;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Accounts;

/// <summary>
/// Exports ledgers and vouchers as Tally XML (Gateway of Tally → Import Data). Customers and suppliers become ledgers
/// under Sundry Debtors / Sundry Creditors; every posted document becomes one voucher with its ledger lines.
/// </summary>
public class TallyExportService(IAppDbContext db, CompanyService company)
{
    public async Task<(byte[] Bytes, string FileName)> ExportAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var c = await company.SettingsAsync(ct);
        var accounts = await db.Set<LedgerAccount>().AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        var parties = await db.Set<Party>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var entries = await db.Set<LedgerEntry>().AsNoTracking().Where(e => e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync(ct);

        string LedgerName(LedgerEntry e) => e.PartyId is { } p && parties.TryGetValue(p, out var party) ? party.Name : accounts[e.AccountId].Name;

        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
        {
            w.WriteStartElement("ENVELOPE");
            w.WriteStartElement("HEADER");
            w.WriteElementString("TALLYREQUEST", "Import Data");
            w.WriteEndElement();
            w.WriteStartElement("BODY");
            w.WriteStartElement("IMPORTDATA");
            w.WriteStartElement("REQUESTDESC");
            w.WriteElementString("REPORTNAME", "All Masters");
            w.WriteStartElement("STATICVARIABLES");
            w.WriteElementString("SVCURRENTCOMPANY", c.Name);
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("REQUESTDATA");

            foreach (var a in accounts.Values.Where(a => a.Code is not (SystemAccounts.Debtors or SystemAccounts.Creditors)))
                Ledger(w, a.Name, a.Group, a.OpeningBalance, null);
            foreach (var p in parties.Values)
                Ledger(w, p.Name, p.IsCustomer && (!p.IsSupplier || p.OpeningBalance >= 0) ? AccountGroups.Debtors : AccountGroups.Creditors, p.OpeningBalance, p);

            foreach (var g in entries.GroupBy(e => (e.SourceType, e.SourceId, e.IsReversal)))
            {
                var first = g.First();
                w.WriteStartElement("TALLYMESSAGE");
                w.WriteAttributeString("xmlns", "UDF", null, "TallyUDF");
                w.WriteStartElement("VOUCHER");
                var type = VoucherType(first.SourceType, first.DocNo);
                w.WriteAttributeString("VCHTYPE", type);
                w.WriteAttributeString("ACTION", "Create");
                w.WriteElementString("DATE", first.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                w.WriteElementString("VOUCHERTYPENAME", type);
                w.WriteElementString("VOUCHERNUMBER", first.IsReversal ? first.DocNo + "-CAN" : first.DocNo);
                w.WriteElementString("NARRATION", first.Narration ?? "");
                if (g.FirstOrDefault(e => e.PartyId != null) is { } pe) w.WriteElementString("PARTYLEDGERNAME", LedgerName(pe));
                foreach (var e in g)
                {
                    w.WriteStartElement("ALLLEDGERENTRIES.LIST");
                    w.WriteElementString("LEDGERNAME", LedgerName(e));
                    w.WriteElementString("ISDEEMEDPOSITIVE", e.Debit > 0 ? "Yes" : "No");
                    // Tally signs debits negative.
                    w.WriteElementString("AMOUNT", (e.Debit > 0 ? -e.Debit : e.Credit).ToString("0.00", CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            }

            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }
        return (new UTF8Encoding(false).GetBytes(sb.ToString()), $"tally-{from:yyyyMMdd}-{to:yyyyMMdd}.xml");
    }

    private static void Ledger(XmlWriter w, string name, string parent, decimal opening, Party? p)
    {
        w.WriteStartElement("TALLYMESSAGE");
        w.WriteAttributeString("xmlns", "UDF", null, "TallyUDF");
        w.WriteStartElement("LEDGER");
        w.WriteAttributeString("NAME", name);
        w.WriteAttributeString("ACTION", "Create");
        w.WriteStartElement("NAME.LIST");
        w.WriteElementString("NAME", name);
        w.WriteEndElement();
        w.WriteElementString("PARENT", parent);
        w.WriteElementString("OPENINGBALANCE", (-opening).ToString("0.00", CultureInfo.InvariantCulture));
        if (p is not null)
        {
            if (!string.IsNullOrEmpty(p.Gstin))
            {
                w.WriteElementString("PARTYGSTIN", p.Gstin);
                w.WriteElementString("GSTREGISTRATIONTYPE", "Regular");
            }
            if (!string.IsNullOrEmpty(p.StateCode)) w.WriteElementString("LEDSTATENAME", Gst.StateName(p.StateCode));
            if (!string.IsNullOrEmpty(p.Address))
            {
                w.WriteStartElement("ADDRESS.LIST");
                w.WriteElementString("ADDRESS", p.Address);
                if (!string.IsNullOrEmpty(p.City)) w.WriteElementString("ADDRESS", p.City);
                w.WriteEndElement();
            }
        }
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static string VoucherType(string source, string docNo) => source switch
    {
        "SalesInvoice" => "Sales",
        "SalesReturn" => "Credit Note",
        "PurchaseInvoice" => "Purchase",
        "PurchaseReturn" => "Debit Note",
        "Voucher" when docNo.StartsWith("RCT") => "Receipt",
        "Voucher" when docNo.StartsWith("PMT") || docNo.StartsWith("EXP") => "Payment",
        "Voucher" when docNo.StartsWith("CTR") => "Contra",
        _ => "Journal",
    };
}
