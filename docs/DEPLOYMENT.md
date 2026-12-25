# Textile ERP: installing and running it at the shop

The app runs on one Windows PC or server in the shop (the "server"). Every counter, office PC and phone on the shop
network opens it in a browser. Nothing goes to the internet.

Setting up a new shop? Work through [FIRST_SHOP_TRIAL.md](FIRST_SHOP_TRIAL.md): the order of the visit, the printer
trial and the go-live checks. This file has the details it points to.

```
Counter PCs / office PCs / phones ──(shop network, http://<server-ip>:5080)──> Server: TextileErp service ──> PostgreSQL
```

## 1. What the server needs

| | |
|---|---|
| Windows | Windows 10/11 Pro or Windows Server 2019+, 64-bit, 8 GB RAM, SSD |
| PostgreSQL | 16 or newer (18 recommended), installed with the default options. Note the `postgres` password you choose. |
| Network | A fixed IP address for the server (set it on the router, "DHCP reservation"), so the counters can always find it. |
| Power | A UPS. A power cut during a write is the most common cause of lost data in small shops. |

.NET does **not** need to be installed: the package includes it.

## 2. Build the package (on the developer PC)

```powershell
.\deploy\publish.ps1
```

This builds the web app and the server into `dist\TextileErp` (about 130 MB). Copy that folder to the server,
for example to `D:\Setup\TextileErp`.

## 3. First install (on the server)

Open PowerShell **as Administrator** in the copied folder:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\deploy\install-service.ps1 -CreateDatabase
```

It asks for the PostgreSQL `postgres` password once, then:

- copies the app to `C:\TextileErp`;
- creates a database login `textile_erp` with a long random password, and the database `textile_erp`;
- writes the connection to `C:\TextileErp\appsettings.Production.json` and `App_Data\pgpass.conf`. Only Administrators,
  SYSTEM and the service can read them. The password is never shown and is not stored anywhere else;
- installs the **TextileErp** Windows service under its own low-privilege account (`NT SERVICE\TextileErp`), starting
  automatically after PostgreSQL and restarting itself if it stops;
- opens port 5080 in Windows Firewall for **private and domain networks only**;
- starts the service and prints the addresses to use.

Options: `-Port 8080`, `-InstallDir D:\TextileErp`, `-DbHost 192.168.1.20` (PostgreSQL on another machine).
To use a database login you created yourself, leave out `-CreateDatabase` and type that login's password when asked.

> If Windows reports the network as **Public**, the firewall rule does not apply. In Settings → Network, set the shop
> network to **Private**.

### First sign-in

Open `http://localhost:5080` on the server. Sign in as `admin` with the password from `appsettings.json` → `Seed:AdminPassword`
(`Admin@123` unless you changed it before publishing). The app makes you choose a new password straight away.

Then, in order:

1. **Administration → Company & settings**: name, GSTIN, state, address, bank details, invoice footer. These print on every bill.
2. **Administration → Locations**: the showroom and godown (two are created for you).
3. **Administration → Users** and **Roles & permissions**: one user per person. Don't share logins: the audit log records who did what.
4. **Administration → POS terminals**: one per counter, with its default location.
5. **Masters**: check the GST groups and units, then load data (section 5).
6. Set up backups (section 4). **Do this on day one.**

### Counter PCs

On each counter PC open `http://<server-ip>:5080` in Chrome or Edge and make it the home page. For thermal bills, set
the receipt printer as the default printer and, in the browser's print dialog, choose "Margins: None" once. The bill is
laid out for 80 mm paper. Barcode labels print from **Inventory → Barcode labels** to the label printer.

## 4. Backups

```powershell
# As Administrator, on the server:
.\deploy\schedule-backup.ps1 -At 22:00 -CopyTo E:\ErpBackups
```

- Runs every night at 22:00 as SYSTEM (also if nobody is signed in; a missed run happens when the PC is next on).
- Writes `C:\TextileErp\backups\textile_erp_<date>_daily.dump`, checks that the file can be read back, keeps 30 days
  (and always the 7 newest), and logs to `backups\backup.log`.
- `-CopyTo` puts a second copy on another disk, a USB drive or a network share. **Keep one copy away from the server.**
  A backup on the same disk does not survive a failed disk, theft or ransomware. Take a USB copy home once a week.
- It runs once straight away, so you know it works.
- **The owner sees it on the dashboard.** Each nightly run writes `App_Data\backup-status.json`, and the dashboard
  (Administrator only) shows a "last backup" card: green when last night's backup and its second copy worked, amber
  when there is no second copy or backups are not set up, red when the last run failed or there has been no backup for
  a day and a half. Manual and before-upgrade backups don't change it.

Back up by hand at any time (before a year-end close, for example):

```powershell
.\deploy\backup.ps1 -Tag manual
```

### Test your backups: a restore drill, once a month

```powershell
.\deploy\restore.ps1 -File C:\TextileErp\backups\<newest>.dump -Drill
```

This restores the backup into a scratch database, prints how many items, bills, vouchers and so on it holds next to
the live numbers, and drops the scratch database. The live data is not touched.

### Restore for real

Only when the data is lost or damaged. Everything entered after the backup is lost.

```powershell
.\deploy\restore.ps1 -File C:\TextileErp\backups\<file>.dump
```

You type the database name to confirm. The script backs up the current data first (tag `before-restore`, so even a
restore can be undone), stops the service, restores in one transaction (an error leaves the database as it was), and
starts the service again.

### Moving to a new server

Install PostgreSQL and the app on the new server with `install-service.ps1 -CreateDatabase`. Copy the newest backup
across and run `restore.ps1` with it. Also copy `C:\TextileErp\App_Data\jwt.key` from the old server; without it,
everyone only has to sign in again.

## 5. Loading data from Excel

**Administration → Import from Excel**:

1. Pick what to load: **Items and variants**, **Customers and suppliers**, or **Opening stock**.
2. **Download template**, and fill it. The second sheet, "Valid values", lists the units, GST groups, categories,
   state codes and locations the app accepts.
3. Upload it and press **Check file**. Every row is validated exactly as the screens would. Problems are listed by
   row number. **Nothing is saved unless every row is valid**, so a half-loaded sheet cannot happen.
4. Press **Import**.

| Sheet | Notes |
|---|---|
| Items | One row per variant (size / colour). Rows with the same item code (or, with no code, the same name) become one item. Leave code / SKU / barcode empty to have them generated. New categories and brands are created. Loading the sheet again updates the items. |
| Customers and suppliers | Matched to existing parties by code, GSTIN or name, then updated. Opening balance with Dr (they owe you) or Cr (you owe them). |
| Opening stock | Load items first. Rows are grouped per location into a **draft** opening stock journal: check it under **Inventory → Opening stock** and post it. Fabric rolls get roll numbers and barcodes if the sheet leaves them empty. |

Order: items → parties → opening stock → account opening balances (**Accounts → Chart of accounts**).

## 6. Upgrading to a new version

Build the new package (section 2), copy it to the server, and as Administrator in the new folder:

```powershell
.\deploy\install-service.ps1
```

It backs up the database (tag `before-upgrade`; it stops if the backup fails), stops the service, replaces the program
files, and starts it again. The database is upgraded automatically at startup. Settings, keys, logs and backups are
kept. Upgrade after closing time: counters are offline for about a minute.

To go back, reinstall the previous package and restore its `before-upgrade` backup.

## 7. Day-to-day

| | |
|---|---|
| Is it running? | `http://<server-ip>:5080/api/health` shows `"status":"ok"`. Or `Get-Service TextileErp`. |
| Restart | `Restart-Service TextileErp` (as Administrator) |
| Logs | `C:\TextileErp\logs\erp-<date>.log` (30 days kept); startup failures also go to Windows Event Viewer → Application |
| Who changed what | **Administration → Audit log** in the app |
| Version | `C:\TextileErp\version.txt` |
| Month end | After GSTR-1 and GSTR-3B are filed: **Administration → Financial years → Lock up to** the end of that month |
| API reference | Developer PCs only (`/api/docs` in Development); the shop server doesn't show it |
| Remove | `.\deploy\uninstall-service.ps1`: removes the service, firewall rule and scheduled backup; keeps data and backups |

## 8. Security notes

- The app uses plain HTTP on the shop network only. **Never forward port 5080 on the router to the internet.**
  For access from outside the shop, use a VPN (for example WireGuard or Tailscale) rather than opening the port.
- Keep Windows Update and PostgreSQL minor updates on.
- PostgreSQL itself should accept connections from `localhost` only (the default). The app is the only thing that talks to it.
- Sign-in is limited to 10 tries a minute per PC. Sessions expire, and passwords are stored hashed.
- Give each user only the roles they need. Counter staff need only the *Cashier* role.

## 9. Troubleshooting

| Symptom | Check |
|---|---|
| Counter PCs can't open the app, server can | Network set to Public (section 3); wrong IP; another firewall/antivirus blocking 5080 |
| Service starts then stops | `logs\erp-*.log` and Event Viewer. Usually PostgreSQL not running, or a wrong database password: rerun `install-service.ps1 -ResetDbPassword` |
| "Backup FAILED" in backup.log | PostgreSQL stopped, disk full, or the `-CopyTo` drive is not connected |
| Bills print with big margins | Browser print dialog: Margins None, Scale 100%, the thermal printer selected |
| Forgot the admin password | Another user with the *Administrator* role sets a new one under Administration → Users (they must change it at next sign-in) |
