param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $projectRoot
foreach ($line in @(Get-Content -LiteralPath (Join-Path $projectRoot '.env') -ErrorAction SilentlyContinue)) {
  if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$') {
    $name = $matches[1]
    $value = $matches[2].Trim()
    if ($value.Length -ge 2 -and (($value.StartsWith('"') -and $value.EndsWith('"')) -or ($value.StartsWith("'") -and $value.EndsWith("'")))) { $value = $value.Substring(1,$value.Length-2) }
    if ([string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($name))) { [Environment]::SetEnvironmentVariable($name,$value) }
  }
}
if ([string]::IsNullOrWhiteSpace($env:DORM_MYSQL_CONNECTION)) {
  throw 'MySQL là bắt buộc. Hãy khởi động MySQL/MariaDB và đặt biến DORM_MYSQL_CONNECTION trước khi chạy scripts/start.ps1.'
}
$stateDir = Join-Path $projectRoot '.local'
New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
foreach ($port in @(3000,5001,5002,5003)) {
  $client = [Net.Sockets.TcpClient]::new()
  try {
    $connected = $client.ConnectAsync('127.0.0.1', $port).Wait(300)
    if ($connected -and $client.Connected) { throw "Port $port đang được sử dụng. Hãy dừng phiên ứng dụng cũ trước." }
  } catch [System.AggregateException] { } finally { $client.Dispose() }
}
if (-not $SkipBuild) {
  foreach ($service in @('StudentService','DormitoryService','RegistrationService')) {
    & dotnet build (Join-Path $projectRoot "services\$service\$service.csproj") --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build $service thất bại" }
  }
}
$secretPath = Join-Path $stateDir 'jwt-secret.txt'
if (-not $env:DORM_JWT_SECRET) {
  if (-not (Test-Path -LiteralPath $secretPath)) {
    [IO.File]::WriteAllText($secretPath, [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48)))
  }
  $env:DORM_JWT_SECRET = [IO.File]::ReadAllText($secretPath)
}
$serviceSecretPath = Join-Path $stateDir 'service-secret.txt'
if (-not $env:DORM_SERVICE_SECRET) {
  if (-not (Test-Path -LiteralPath $serviceSecretPath)) {
    [IO.File]::WriteAllText($serviceSecretPath, [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48)))
  }
  $env:DORM_SERVICE_SECRET = [IO.File]::ReadAllText($serviceSecretPath)
}
$started = @()
try {
  foreach ($service in @('StudentService','DormitoryService','RegistrationService')) {
    $exe = Join-Path $projectRoot "services\$service\bin\Debug\net8.0\$service.exe"
    $process = Start-Process -FilePath $exe -WorkingDirectory $projectRoot -WindowStyle Hidden -RedirectStandardOutput (Join-Path $stateDir "$service.log") -RedirectStandardError (Join-Path $stateDir "$service.err.log") -PassThru
    $started += @{ id=$process.Id; name=$service; executable=$exe }
  }
  $nodePath = (Get-Command node -ErrorAction Stop).Source
  $web = Start-Process -FilePath $nodePath -ArgumentList 'server.js' -WorkingDirectory (Join-Path $projectRoot 'web') -WindowStyle Hidden -RedirectStandardOutput (Join-Path $stateDir 'web.log') -RedirectStandardError (Join-Path $stateDir 'web.err.log') -PassThru
  $started += @{ id=$web.Id; name='web'; executable=$nodePath }
  $started | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $stateDir 'processes.json')
  $ready = $false
  for ($attempt=0; $attempt -lt 30; $attempt++) {
    try {
      $failed = @($started | Where-Object { -not (Get-Process -Id $_.id -ErrorAction SilentlyContinue) })
      if ($failed.Count -gt 0) { throw "Dịch vụ thoát khi khởi động: $($failed.name -join ', ')" }
      foreach ($port in @(5001,5002,5003)) { $null = Invoke-RestMethod "http://localhost:$port/health" -TimeoutSec 2 }
      $null = Invoke-WebRequest 'http://127.0.0.1:3000' -TimeoutSec 2 -UseBasicParsing
      $ready=$true; break
    } catch { Start-Sleep -Milliseconds 500 }
  }
  if (-not $ready) { throw 'Ứng dụng chưa sẵn sàng. Xem log trong .local.' }
  Write-Host 'HAU KTX: http://localhost:3000'
  Write-Host 'API: Student 5001, Dormitory 5002, Registration 5003'
} catch {
  foreach ($record in $started) { Stop-Process -Id $record.id -ErrorAction SilentlyContinue }
  throw "Không thể khởi động HAU KTX. Kiểm tra MySQL, biến DORM_MYSQL_CONNECTION, quyền tạo database/bảng và log trong .local. Chi tiết: $($_.Exception.Message)"
}
