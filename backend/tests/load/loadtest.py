"""
Load test for the Textile ERP API. Run it ONLY against a scratch database: it imports 3,000 items, posts
opening stock and bills 1,000 counter sales. Needs Python 3 with openpyxl.

Start an API instance on an empty scratch database (for example port 5082), then:
    python -I loadtest.py http://localhost:5082 <empty work folder>
Add a third argument ("skip") to rerun the billing and report timings without loading the items again.
"""
import json, random, statistics, sys, threading, time, urllib.request, urllib.error, uuid
import openpyxl

BASE = sys.argv[1].rstrip('/') + '/api/v1'
WORK = sys.argv[2]
random.seed(7)
token = None


def call(method, path, body=None, raw=None, ctype=None):
    data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if token: req.add_header('Authorization', 'Bearer ' + token)
    if data is not None: req.add_header('Content-Type', ctype or 'application/json')
    t = time.perf_counter()
    try:
        with urllib.request.urlopen(req, timeout=300) as r:
            body = r.read()
    except urllib.error.HTTPError as e:
        raise RuntimeError(f'{method} {path} -> {e.code}: {e.read()[:300]!r}')
    ms = (time.perf_counter() - t) * 1000
    return (json.loads(body) if body[:1] in (b'{', b'[') else body), ms


def upload(kind, path, commit, extra=''):
    boundary = uuid.uuid4().hex
    with open(path, 'rb') as f: content = f.read()
    raw = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="x.xlsx"\r\n'
           'Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n').encode() + content + f'\r\n--{boundary}--\r\n'.encode()
    return call('POST', f'/admin/import/{kind}?commit={str(commit).lower()}{extra}', raw=raw, ctype=f'multipart/form-data; boundary={boundary}')


def fill(template_bytes, out, rows):
    tpl = f'{WORK}/tpl.xlsx'
    open(tpl, 'wb').write(template_bytes)
    wb = openpyxl.load_workbook(tpl); ws = wb.worksheets[0]
    ws.delete_rows(2, ws.max_row)
    for r in rows: ws.append(r)
    wb.save(out)


def pct(xs, p): return sorted(xs)[min(len(xs) - 1, int(len(xs) * p / 100))]
def summary(name, xs): print(f'  {name:<34} n={len(xs):>5}  p50={statistics.median(xs):7.0f} ms  p95={pct(xs, 95):7.0f} ms  max={max(xs):7.0f} ms')


login, _ = call('POST', '/auth/login', {'username': 'admin', 'password': 'Admin@123'})
token = login['accessToken']
company, _ = call('GET', '/admin/company')
company.update(name='Perf Textiles', stateCode='33', gstin='33ABCDE1234F1Z7')
call('PUT', '/admin/company', company)

LOAD = len(sys.argv) < 4  # pass a third argument to skip the data load on a rerun
# ---------------------------------------------------------------- 1. items by Excel import: 1,000 items x 3 sizes
ITEMS, SIZES = 1000, ['S', 'M', 'L']
tpl, _ = call('GET', '/admin/import/Items/template')
rows = []
for i in range(ITEMS):
    code = f'P{i:05d}'
    group = random.choice(['GST 5% (fabrics)', 'Apparel & made-ups (value based)', 'GST 12%'])
    price = random.choice([299, 499, 799, 1299, 2499, 3999])
    for s in SIZES:
        rows.append([code, f'Perf item {i}', random.choice(['Sarees', 'Dhotis', 'Readymade - Men', 'Readymade - Women']), 'PerfBrand', 'Cotton',
                     '6211', 'PCS', group, 'Piece', 'N', '5', s, 'Red', f'{code}-{s}', '', price, price, round(price * .9), round(price * .6)])
fill(tpl, f'{WORK}/items.xlsx', rows)
print(f'1. Item import: {len(rows)} variant rows')
if LOAD: r, ms = upload('Items', f'{WORK}/items.xlsx', False); print(f'  check  {ms/1000:6.1f} s  created={r["created"]} errors={len(r["errors"])}')
if LOAD: r, ms = upload('Items', f'{WORK}/items.xlsx', True); print(f'  import {ms/1000:6.1f} s  committed={r["committed"]}')

# ---------------------------------------------------------------- 2. opening stock for every variant
tpl, _ = call('GET', '/admin/import/OpeningStock/template')
fill(tpl, f'{WORK}/stock.xlsx', [['SHOWROOM', row[13], 1000, '', '', ''] for row in rows])
if LOAD: r, ms = upload('OpeningStock', f'{WORK}/stock.xlsx', True); print(f'2. Opening stock import {ms/1000:6.1f} s  lines={r["created"]}')
journals, _ = call('GET', '/inventory/journals?kind=Opening&pageSize=10')
for j in (journals['items'] if LOAD else []):
    _, ms = call('POST', f'/inventory/journals/{j["id"]}/post'); print(f'  post journal ({j.get("lines")} lines) {ms/1000:6.1f} s')

# ---------------------------------------------------------------- 3. four counters billing at once
shop = [l for l in call('GET', '/masters/locations')[0]['items'] if l['code'] == 'SHOWROOM'][0]['id']
terms = call('GET', '/pos/terminals')[0]['items']
while len(terms) < 4:
    n = len(terms) + 1
    call('POST', '/pos/terminals', {'id': 0, 'code': f'C{n}', 'name': f'Counter {n}', 'locationId': shop, 'isActive': True, 'version': 0})
    terms = call('GET', '/pos/terminals')[0]['items']
skus = [row[13] for row in rows]
ids = {}
for sku in random.sample(skus, 300):
    v, _ = call('GET', f'/inventory/lookup?code={sku}')
    if v['salePrice'] > 0:   # bills cannot carry a ₹0 line
        ids[sku] = (v['variantId'], v['salePrice'])
lookups = []
for sku in random.sample(skus, 300):
    _, ms = call('GET', f'/inventory/lookup?code={sku}'); lookups.append(ms)

BILLS_PER_COUNTER = 250
calc_ms, checkout_ms, errors = [], [], []
lock = threading.Lock()


def counter(term):
    for _ in range(BILLS_PER_COUNTER):
        lines = [{'id': 0, 'variantId': ids[s][0], 'qty': random.randint(1, 2), 'rate': ids[s][1], 'discountPercent': 0, 'discountAmount': 0, 'trackLots': False,
                  'taxableAmount': 0, 'taxRate': 0, 'cgst': 0, 'sgst': 0, 'igst': 0, 'lineTotal': 0} for s in random.sample(list(ids), random.randint(1, 5))]
        doc = {'id': 0, 'type': 'SalesInvoice', 'channel': 'Counter', 'date': time.strftime('%Y-%m-%d'), 'locationId': shop, 'terminalId': term,
               'partyName': 'Walk-in', 'status': 'Draft', 'priceIncludesTax': True, 'lines': lines, 'payments': [], 'version': 0}
        try:
            c, ms1 = call('POST', '/docs/calculate', doc)
            doc['lines'] = c['lines']
            doc['payments'] = [{'mode': 'Cash', 'amount': c['netAmount']}]
            _, ms2 = call('POST', '/pos/checkout', doc)
            with lock: calc_ms.append(ms1); checkout_ms.append(ms2)
        except Exception as e:
            with lock: errors.append(str(e)[:200])


for t in terms[:4]:
    try: call('POST', '/pos/shifts', {'terminalId': t['id'], 'openingCash': 1000})
    except RuntimeError as e:
        if 'already open' not in str(e): raise
start = time.perf_counter()
threads = [threading.Thread(target=counter, args=(t['id'],)) for t in terms[:4]]
for th in threads: th.start()
for th in threads: th.join()
elapsed = time.perf_counter() - start
print(f'3. Counter billing: 4 counters x {BILLS_PER_COUNTER} bills in {elapsed:.0f} s = {len(checkout_ms)/elapsed*60:.0f} bills/minute, errors={len(errors)}')
for e in errors[:3]: print('   ', e)
summary('barcode lookup', lookups)
summary('bill total (calculate)', calc_ms)
summary('checkout (post bill)', checkout_ms)

# ---------------------------------------------------------------- 4. screens and reports on that volume
print('4. Screens and reports')
cash_id = [a for a in call('GET', '/accounts/ledgers?type=CashBank&pageSize=50')[0]['items'] if a['code'] == 'CASH'][0]['id']
for name, path in [('dashboard', '/dashboard'), ('stock enquiry (search)', '/inventory/stock?search=P00&pageSize=50'),
                   ('sales register (month)', '/reports/sales-register'), ('daily sales', '/reports/daily-sales'),
                   ('sales analysis by item', '/reports/sales-analysis?groupBy=item'), ('stock summary', '/reports/stock-summary'),
                   ('stock aging', '/reports/stock-aging'), ('HSN summary', '/reports/hsn-summary'), ('GSTR-1 B2C', '/reports/gstr1-b2c'),
                   ('GSTR-3B', '/reports/gstr3b'), ('trial balance', '/reports/trial-balance'), ('balance sheet', '/reports/balance-sheet'),
                   ('day book', '/reports/day-book'), ('stock summary Excel', '/reports/stock-summary/excel'),
                   ('sales register, whole year', '/reports/sales-register?from=2026-04-01&to=2027-03-31'),
                   ('sales register Excel, Dec', '/reports/sales-register/excel'),
                   ('sales analysis, year, by item', '/reports/sales-analysis?groupBy=item&from=2026-04-01&to=2027-03-31'),
                   ('sales analysis, year, by month', '/reports/sales-analysis?groupBy=month&from=2026-04-01&to=2027-03-31'),
                   ('HSN summary, whole year', '/reports/hsn-summary?from=2026-04-01&to=2027-03-31'),
                   ('day book, one month', '/reports/day-book?from=2026-11-01&to=2026-11-30'),
                   ('cash ledger, whole year', '/reports/ledger?accountId=' + str(cash_id) + '&from=2026-04-01&to=2027-03-31'),
                   ('counter bill list (page 1)', '/docs?type=SalesInvoice&channel=Counter&pageSize=25'),
                   ('bill search by number', '/docs?type=SalesInvoice&search=00500')]:
    times = [call('GET', path)[1] for _ in range(3)]
    print(f'  {name:<34} {statistics.median(times):7.0f} ms')
