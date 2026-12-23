# Saves or restores the seeded demo database, so every recording starts from the same shop.
# Uses the THROWAWAY PostgreSQL on port 5433 only. Stop the demo app (port 5090) first, start it again afterwards.
#   reset-demo-db.ps1 -Save    : keep the current textile_erp_demo as the snapshot textile_erp_demo_seeded
#   reset-demo-db.ps1          : throw away textile_erp_demo and restore it from the snapshot
#   reset-demo-db.ps1 -Fresh   : throw away textile_erp_demo and start from an empty one (then start the app and run seed.mjs)
param([switch]$Save, [switch]$Fresh)
$ErrorActionPreference = 'Stop'
$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
function Invoke-Sql($sql) { & $psql -h localhost -p 5433 -U postgres -d postgres -v ON_ERROR_STOP=1 -tAc $sql; if ($LASTEXITCODE) { throw "psql failed: $sql" } }
if (Get-NetTCPConnection -LocalPort 5090 -State Listen -ErrorAction SilentlyContinue) { throw 'Stop the demo app on port 5090 first.' }
if ($Save) {
  Invoke-Sql "drop database if exists textile_erp_demo_seeded"
  Invoke-Sql "create database textile_erp_demo_seeded template textile_erp_demo"
  'Snapshot saved.'
} elseif ($Fresh) {
  Invoke-Sql "drop database if exists textile_erp_demo with (force)"
  Invoke-Sql "create database textile_erp_demo"
  'Empty demo database created. Start the app, then run seed.mjs.'
} else {
  Invoke-Sql "drop database if exists textile_erp_demo with (force)"
  Invoke-Sql "create database textile_erp_demo template textile_erp_demo_seeded"
  'Demo database restored from the snapshot.'
}
