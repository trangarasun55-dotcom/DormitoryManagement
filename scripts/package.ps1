param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $projectRoot 'submission' }
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$recursiveRoots = @('services','web','tests','data','docs','database') | ForEach-Object { [IO.Path]::GetFullPath((Join-Path $projectRoot $_)) }
foreach ($recursiveRoot in $recursiveRoots) {
  if ($outputRoot.Equals($recursiveRoot,[StringComparison]::OrdinalIgnoreCase) -or $outputRoot.StartsWith($recursiveRoot + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
    throw "Thư mục đầu ra ZIP không được nằm trong thư mục nguồn được quét: $recursiveRoot"
  }
}
New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null
$stage = Join-Path $outputRoot ('HAU-KTX-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
# Only explicit deliverables are copied; local credentials, user data, caches,
# generated build output and exploration/reference files never enter the archive.
$include = @('README.md','.env.example','global.json','services','web','tests','data','database','docs\api','docs\CONTRIBUTIONS.md','scripts\start.ps1','scripts\stop.ps1','scripts\package.ps1')
foreach ($entry in $include) {
  $source = Join-Path $projectRoot $entry
  if (-not (Test-Path -LiteralPath $source)) { continue }
  if (Test-Path -LiteralPath $source -PathType Leaf) {
    $target = Join-Path $stage $entry
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target
  } else {
    foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File) {
      $relative = $file.FullName.Substring($projectRoot.Length + 1)
      if ($relative -match '(^|\\)(bin|obj|node_modules|figma)(\\|$)' -or $relative -match '^services\\data\\' -or $relative -match '\.(log|tmp)$') { continue }
      $target = Join-Path $stage $relative
      New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
      Copy-Item -LiteralPath $file.FullName -Destination $target
    }
  }
}
$reportSource = Join-Path $projectRoot 'docs\report-final.docx'
if (-not (Test-Path -LiteralPath $reportSource -PathType Leaf)) { throw 'Thiếu báo cáo Word cuối cùng: docs\report-final.docx' }
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'docs') | Out-Null
Copy-Item -LiteralPath $reportSource -Destination (Join-Path $stage 'docs\report-final.docx')
$evidenceFiles = @('mysql-profile-first-flow.json','catalog-integrity.json','room-image-integrity.json','ui-live-flow.json','ui-additional-tests.json','ui-history-refresh-tests.json','ui-redesign-tests.json','ui-room-gallery-tests.json','ui-wizard-tests.json','test-results-summary.png','test-results-http.png')
foreach ($name in $evidenceFiles) {
  $source = Join-Path $projectRoot "docs\evidence\$name"
  if (-not (Test-Path -LiteralPath $source)) { throw "Thiếu kết quả kiểm thử: docs\evidence\$name" }
  $target = Join-Path $stage "docs\evidence\$name"
  New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
  Copy-Item -LiteralPath $source -Destination $target
}
$required = @('README.md','.env.example','global.json','database\mysql-init.sql','database\verify.sql','services\StudentService\Program.cs','services\DormitoryService\Program.cs','services\RegistrationService\Program.cs','web\app.js','web\assets\buildings\toa-a.webp','web\assets\buildings\toa-b.webp','web\assets\buildings\toa-c.webp','web\assets\visual-provenance.json','web\assets\fonts\fonts.css','docs\report-final.docx','docs\CONTRIBUTIONS.md','docs\api\README.md','docs\api\HAU-KTX.postman_collection.json','tests\backend\profile-first-flow.ps1','tests\backend\catalog-integrity.ps1','data\seed\student\students.json','data\seed\student\accounts.json','scripts\start.ps1','scripts\stop.ps1') + @($evidenceFiles | ForEach-Object { "docs\evidence\$_" })
foreach ($item in $required) { if (-not (Test-Path -LiteralPath (Join-Path $stage $item))) { throw "Thiếu sản phẩm bắt buộc: $item" } }
$wordFiles = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Filter '*.docx')
$pdfFiles = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Filter '*.pdf')
if ($wordFiles.Count -ne 1 -or $pdfFiles.Count -ne 0) { throw 'Gói nộp chỉ chứa một báo cáo Word cuối cùng và không kèm bản PDF.' }
$evidenceImages = @(Get-ChildItem -LiteralPath (Join-Path $stage 'docs\evidence') -Recurse -File | Where-Object Extension -Match '^\.(png|jpe?g|webp)$')
if (@($evidenceImages | Where-Object Name -NotIn @('test-results-summary.png','test-results-http.png')).Count -gt 0) { throw 'Gói nộp chỉ được giữ ảnh màn hình kết quả kiểm thử.' }
$roomAssets = @(Get-ChildItem -LiteralPath (Join-Path $stage 'web\assets\rooms') -File -Filter '*.webp')
if ($roomAssets.Count -ne 54 -or @($roomAssets | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } | Sort-Object -Unique).Count -ne 54) { throw 'Bộ ảnh phòng phải có đúng 54 ảnh riêng biệt.' }
$seedStudents = Get-Content -LiteralPath (Join-Path $stage 'data\seed\student\students.json') -Raw | ConvertFrom-Json
$seedRooms = Get-Content -LiteralPath (Join-Path $stage 'data\seed\dormitory\rooms.json') -Raw | ConvertFrom-Json
if ($seedStudents.Count -ne 200 -or $seedRooms.Count -ne 54) { throw 'Quy mô dữ liệu mẫu không khớp yêu cầu 200 sinh viên, 54 phòng.' }
$imageEvidencePath=Join-Path $stage 'docs\evidence\room-image-integrity.json'
if (-not (Test-Path -LiteralPath $imageEvidencePath)) { throw 'Thiếu minh chứng đối chiếu số giường với sức chứa.' }
$imageEvidence=Get-Content -LiteralPath $imageEvidencePath -Raw | ConvertFrom-Json
if ($imageEvidence.passed -ne $true -or $imageEvidence.total -ne 54) { throw 'Bộ ảnh phòng chưa đạt kiểm tra số giường.' }
$manifest = Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
  [pscustomobject]@{ path=$_.FullName.Substring($stage.Length + 1).Replace('\','/'); bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stage 'MANIFEST.json') -Encoding utf8
$archive = Join-Path $outputRoot 'HAU-KTX-Submission.zip'
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive -Force
# The unique stage folder is created above inside this exact output root.
if ([IO.Path]::GetFullPath($stage).StartsWith($outputRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $stage -Recurse -Force }
Write-Host $archive
