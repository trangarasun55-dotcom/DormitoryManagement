$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$stateFile = Join-Path $projectRoot '.local\processes.json'
if (-not (Test-Path -LiteralPath $stateFile)) { Write-Host 'Không có phiên được scripts/start.ps1 khởi động.'; exit }
$records = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json
foreach ($record in $records) {
  $running = Get-Process -Id $record.id -ErrorAction SilentlyContinue
  if ($running -and $running.Path -eq $record.executable) { Stop-Process -Id $record.id; Write-Host "Đã dừng $($record.name)." }
}
Remove-Item -LiteralPath $stateFile
