<#
.SYNOPSIS
  Restores a backup made by backup.ps1, or (with -Drill) tests that a backup restores, without touching the live data.

.DESCRIPTION
  -Drill restores the file into a scratch database, prints row counts next to the live database's, and drops the
  scratch database. Do a drill once a month: a backup you have never restored is a hope, not a backup.

  A real restore replaces ALL data in the live database with the backup's:
    1. asks you to type the database name to confirm,
    2. backs up the current database first (tag before-restore), so the restore itself can be undone,
    3. stops the service, restores in one transaction (any error leaves the database as it was), starts the service.
  Run it as Administrator when the service is installed (it reads App_Data\pgpass.conf and stops the service).

.EXAMPLE
  .\deploy\restore.ps1 -File C:\TextileErp\backups\textile_erp_2026-12-20_220000_daily.dump -Drill
  .\deploy\restore.ps1 -File C:\TextileErp\backups\textile_erp_2026-12-20_220000_daily.dump
#>
param(
    [Parameter(Mandatory)][string]$File,
    [string]$InstallDir = 'C:\TextileErp',
    [switch]$Drill,
    [switch]$Force,
    [string]$PgBin
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"
$File = (Resolve-Path $File).Path
$settings = Read-AppSettings $InstallDir
if (-not $settings) { throw "No appsettings.Production.json in $InstallDir." }
$conn = $settings.ConnectionStrings.Default
$dbHost = Get-ConnPart $conn 'Host'
$dbPort = Get-ConnPart $conn 'Port'; if (-not $dbPort) { $dbPort = '5432' }
$db = Get-ConnPart $conn 'Database'
$dbUser = Get-ConnPart $conn 'Username'
$bin = Find-PgBin $PgBin
$psql = Join-Path $bin 'psql.exe'
$pgRestore = Join-Path $bin 'pg_restore.exe'
$env:PGPASSFILE = Join-Path $InstallDir 'App_Data\pgpass.conf'
$env:PGOPTIONS = '-c client_min_messages=warning'

function Get-Counts([string]$Database) {
    $sql = @"
SELECT t, n FROM (
  SELECT 1 o, 'Items' t, count(*) n FROM items UNION ALL
  SELECT 2, 'Variants', count(*) FROM item_variants UNION ALL
  SELECT 3, 'Parties', count(*) FROM parties UNION ALL
  SELECT 4, 'Bills and invoices', count(*) FROM trade_documents UNION ALL
  SELECT 5, 'Stock movements', count(*) FROM stock_movements UNION ALL
  SELECT 6, 'Vouchers', count(*) FROM vouchers UNION ALL
  SELECT 7, 'Ledger entries', count(*) FROM ledger_entries UNION ALL
  SELECT 8, 'Users', count(*) FROM users) x ORDER BY o
"@
    $map = [ordered]@{}
    $lines = & $psql -h $dbHost -p $dbPort -U $dbUser -d $Database -w -tA -F '|' -v ON_ERROR_STOP=1 -c $sql
    if ($LASTEXITCODE) { throw "Could not read the shop's tables in database '$Database'." }
    foreach ($line in $lines) {
        $p = $line -split '\|'; if ($p.Count -eq 2) { $map[$p[0]] = [long]$p[1] }
    }
    if ($map.Count -eq 0) { throw "Database '$Database' has none of the shop's tables." }
    $map
}

try {
    & $pgRestore --list $File | Out-Null
    if ($LASTEXITCODE) { throw "$File is not a backup made by pg_dump -Fc." }

    if ($Drill) {
        $scratch = "${db}_restore_drill"
        Write-Step "Restoring into a scratch database '$scratch'"
        & $psql -h $dbHost -p $dbPort -U $dbUser -d postgres -w -q -c "DROP DATABASE IF EXISTS `"$scratch`"" | Out-Null
        & $psql -h $dbHost -p $dbPort -U $dbUser -d postgres -w -q -v ON_ERROR_STOP=1 -c "CREATE DATABASE `"$scratch`" TEMPLATE template0 ENCODING 'UTF8'"
        if ($LASTEXITCODE) { throw "Could not create the scratch database (the login needs CREATEDB)." }
        try {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            & $pgRestore -h $dbHost -p $dbPort -U $dbUser -d $scratch -w --no-owner --exit-on-error $File
            if ($LASTEXITCODE) { throw "The restore failed: this backup is not usable." }
            $restored = try { Get-Counts $scratch } catch { throw "The backup restored, but it does not hold the shop's data: $($_.Exception.Message)" }
            $live = try { Get-Counts $db } catch { @{} }
            Write-Host ""
            Write-Host ("{0,-20} {1,12} {2,12}" -f '', 'In backup', 'Live now')
            foreach ($k in $restored.Keys) { Write-Host ("{0,-20} {1,12:N0} {2,12}" -f $k, $restored[$k], $(if ($live.Contains($k)) { '{0:N0}' -f $live[$k] } else { '-' })) }
            Write-Host ""
            Write-Host ("Drill passed: the backup restores ({0:N0} s). The live database was not touched." -f $watch.Elapsed.TotalSeconds) -ForegroundColor Green
        } finally {
            & $psql -h $dbHost -p $dbPort -U $dbUser -d postgres -w -q -c "DROP DATABASE IF EXISTS `"$scratch`"" | Out-Null
        }
        exit 0
    }

    $svc = Get-Service $ServiceName -ErrorAction SilentlyContinue
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($svc -and -not $admin) { throw "Run this as Administrator (it stops and starts the $ServiceName service)." }
    Write-Host "This replaces ALL data in database '$db' with the backup $(Split-Path $File -Leaf) ($('{0:dd-MM-yyyy HH:mm}' -f (Get-Item $File).LastWriteTime))." -ForegroundColor Yellow
    Write-Host "Everything entered after that backup is lost (a safety backup of the current data is taken first)." -ForegroundColor Yellow
    if (-not $Force) {
        $typed = Read-Host "Type the database name ($db) to go ahead"
        if ($typed -ne $db) { Write-Host "Cancelled. Nothing was changed."; exit 1 }
    }

    Write-Step "Backing up the current data first"
    & (Join-Path $PSScriptRoot 'backup.ps1') -InstallDir $InstallDir -Tag 'before-restore' -PgBin $bin
    if ($LASTEXITCODE) { throw "The safety backup failed, so nothing was restored." }
    # Set again: an older backup.ps1 clears it when it ends, and pg_restore below needs it.
    $env:PGPASSFILE = Join-Path $InstallDir 'App_Data\pgpass.conf'

    if ($svc -and $svc.Status -ne 'Stopped') {
        Write-Step "Stopping the service"
        Stop-Service $ServiceName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }
    try {
        Write-Step "Restoring (one transaction: an error leaves the database as it was)"
        & $pgRestore -h $dbHost -p $dbPort -U $dbUser -d $db -w --clean --if-exists --no-owner --single-transaction --exit-on-error $File
        if ($LASTEXITCODE) { throw "The restore failed. The database was left as it was." }
        try {
            $counts = Get-Counts $db
            foreach ($k in $counts.Keys) { Write-Host ("  {0,-20} {1,12:N0}" -f $k, $counts[$k]) }
        } catch { Write-Warning $_.Exception.Message }
    } finally {
        if ($svc) {
            Write-Step "Starting the service"
            Start-Service $ServiceName
        }
    }
    Write-Host "Restore complete." -ForegroundColor Green
} catch {
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
} finally {
    Remove-Item Env:PGPASSFILE, Env:PGOPTIONS -ErrorAction SilentlyContinue
}
