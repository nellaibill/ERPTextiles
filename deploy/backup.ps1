<#
.SYNOPSIS
  Backs up the Textile ERP database (pg_dump custom format), checks the file, and removes old backups.

.DESCRIPTION
  Reads the database details from appsettings.Production.json and the password from App_Data\pgpass.conf,
  both written by install-service.ps1, so no password is typed or stored in a scheduled task.
  Each backup is checked with pg_restore --list. With -CopyTo, it is also copied to a second place
  (another disk, a USB drive or a network share): keep one copy off the server.
  Exits with code 1 when the backup fails, so the scheduled task shows the failure.

.EXAMPLE
  .\deploy\backup.ps1
  .\deploy\backup.ps1 -CopyTo E:\ErpBackups -KeepDays 60
#>
param(
    [string]$InstallDir = 'C:\TextileErp',
    [string]$Destination,
    [string]$CopyTo,
    [int]$KeepDays = 30,
    [int]$KeepAtLeast = 7,
    [string]$Tag = 'daily',
    [string]$PgBin
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"
if (-not $Destination) { $Destination = Join-Path $InstallDir 'backups' }
New-Item -ItemType Directory -Force $Destination | Out-Null
$log = Join-Path $Destination 'backup.log'
function Log([string]$Text) {
    $line = '{0:yyyy-MM-dd HH:mm:ss}  {1}' -f (Get-Date), $Text
    Add-Content $log $line
    Write-Host $line
}

# restore.ps1 and install-service.ps1 run this script in their own PowerShell session: put PGPASSFILE back as it
# was afterwards, or restore.ps1's next step (pg_restore) has no password.
$savedPassFile = $env:PGPASSFILE
# The nightly run leaves a small status file that the owner's dashboard reads (its "last backup" card), so a backup
# that stops working is noticed the next morning, not on the day the disk fails.
$statusFile = Join-Path $InstallDir 'App_Data\backup-status.json'
function Write-BackupStatus([bool]$Ok, [string]$File, [long]$Size, [int]$Tables, [string]$Copied, [string]$Err) {
    if ($Tag -ne 'daily' -or -not (Test-Path (Split-Path $statusFile))) { return }
    try {
        $now = (Get-Date).ToString('o')
        $lastOk = $null
        if (Test-Path $statusFile) {
            try { $lastOk = (Get-Content $statusFile -Raw | ConvertFrom-Json).lastSuccessAt } catch { }
            if ($lastOk -is [datetime]) { $lastOk = $lastOk.ToString('o') }
            if (-not $lastOk) { $lastOk = $null }
        }
        if ($Ok) { $lastOk = $now }
        $status = [ordered]@{ lastAttemptAt = $now; ok = $Ok; lastSuccessAt = $lastOk }
        $status.file = if ($File) { $File } else { $null }
        $status.sizeBytes = $Size
        $status.tables = $Tables
        $status.copiedTo = if ($Copied) { $Copied } else { $null }
        $status.error = if ($Err) { $Err } else { $null }
        [IO.File]::WriteAllText($statusFile, ($status | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
    } catch { Log "Could not write the backup status file: $($_.Exception.Message)" }
}
try {
    $settings = Read-AppSettings $InstallDir
    if (-not $settings) { throw "No appsettings.Production.json in $InstallDir. Run install-service.ps1 first." }
    $conn = $settings.ConnectionStrings.Default
    $dbHost = Get-ConnPart $conn 'Host'
    $dbPort = Get-ConnPart $conn 'Port'; if (-not $dbPort) { $dbPort = '5432' }
    $db = Get-ConnPart $conn 'Database'
    $dbUser = Get-ConnPart $conn 'Username'
    $env:PGPASSFILE = Join-Path $InstallDir 'App_Data\pgpass.conf'
    $bin = Find-PgBin $PgBin

    $file = Join-Path $Destination ('{0}_{1:yyyy-MM-dd_HHmmss}_{2}.dump' -f $db, (Get-Date), $Tag)
    Log "Backing up $db on ${dbHost}:$dbPort to $file"
    & (Join-Path $bin 'pg_dump.exe') -h $dbHost -p $dbPort -U $dbUser -d $db -Fc -Z 6 -w -f $file
    if ($LASTEXITCODE) { throw "pg_dump failed (exit code $LASTEXITCODE)" }

    # A backup that cannot be read is no backup.
    $entries = & (Join-Path $bin 'pg_restore.exe') --list $file
    if ($LASTEXITCODE -or -not ($entries -match 'TABLE DATA')) { throw "The backup file could not be read back" }
    $size = (Get-Item $file).Length
    $tables = @($entries -match 'TABLE DATA').Count
    Log ("OK: {0:N1} MB, {1} tables" -f ($size / 1MB), $tables)

    if ($CopyTo) {
        New-Item -ItemType Directory -Force $CopyTo | Out-Null
        Copy-Item $file $CopyTo -Force
        if ((Get-Item (Join-Path $CopyTo (Split-Path $file -Leaf))).Length -ne $size) { throw "The copy in $CopyTo is incomplete" }
        Log "Copied to $CopyTo"
    }
    Write-BackupStatus $true (Split-Path $file -Leaf) $size $tables $CopyTo $null

    # Retention: drop daily backups older than KeepDays, always keeping the newest KeepAtLeast. Other tags (before-upgrade, manual) stay.
    foreach ($dir in @($Destination, $CopyTo) | Where-Object { $_ }) {
        $old = Get-ChildItem $dir -Filter "${db}_*_daily.dump" | Sort-Object LastWriteTime -Descending |
            Select-Object -Skip $KeepAtLeast | Where-Object LastWriteTime -lt (Get-Date).AddDays(-$KeepDays)
        foreach ($f in $old) { Remove-Item $f.FullName -Force; Log "Removed old backup $($f.Name)" }
    }
    exit 0
} catch {
    Log "FAILED: $($_.Exception.Message)"
    Write-BackupStatus $false $null 0 0 $CopyTo $_.Exception.Message
    exit 1
} finally {
    if ($savedPassFile) { $env:PGPASSFILE = $savedPassFile } else { Remove-Item Env:PGPASSFILE -ErrorAction SilentlyContinue }
}
