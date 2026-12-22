#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Schedules the nightly database backup (Windows Task Scheduler, runs as SYSTEM even when nobody is signed in).

.EXAMPLE
  .\deploy\schedule-backup.ps1                                  # every night at 22:00, kept 30 days
  .\deploy\schedule-backup.ps1 -At 23:30 -CopyTo E:\ErpBackups   # also copy each backup to a second disk
#>
param(
    [string]$InstallDir = 'C:\TextileErp',
    [string]$At = '22:00',
    [string]$CopyTo,
    [int]$KeepDays = 30,
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$taskName = 'TextileErp nightly backup'

if ($Remove) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed the scheduled backup."
    return
}

$script = Join-Path $InstallDir 'deploy\backup.ps1'
if (-not (Test-Path $script)) { throw "$script was not found. Install the app first." }
$arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$script`" -InstallDir `"$InstallDir`" -KeepDays $KeepDays"
if ($CopyTo) { $arguments += " -CopyTo `"$CopyTo`"" }

$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arguments -WorkingDirectory $InstallDir
$trigger = New-ScheduledTaskTrigger -Daily -At $At
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
# Run a missed backup as soon as the server is back on; give up after 2 hours.
$taskSettings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2) -RestartCount 2 -RestartInterval (New-TimeSpan -Minutes 15)
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings `
    -Description 'Backs up the Textile ERP database (deploy\backup.ps1).' -Force | Out-Null

Write-Host "Nightly backup scheduled at $At, kept $KeepDays days, in $InstallDir\backups$(if ($CopyTo) { " and $CopyTo" })." -ForegroundColor Green
Write-Host "Running it once now to check it works..."
Start-ScheduledTask -TaskName $taskName
do { Start-Sleep -Seconds 3 } while ((Get-ScheduledTask -TaskName $taskName).State -eq 'Running')
$result = (Get-ScheduledTaskInfo -TaskName $taskName).LastTaskResult
if ($result -eq 0) { Write-Host "Backup OK. The log is $InstallDir\backups\backup.log" -ForegroundColor Green }
else { Write-Host "The backup failed (result $result). See $InstallDir\backups\backup.log" -ForegroundColor Red; exit 1 }
