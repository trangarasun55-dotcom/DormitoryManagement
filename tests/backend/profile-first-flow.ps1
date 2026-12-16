param([Parameter(Mandatory=$true)][string]$MySqlConnection)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$testRoot = Join-Path $env:TEMP ('dorm-backend-profile-test-' + [Guid]::NewGuid().ToString('N'))
$buildRoot = Join-Path $testRoot 'build'
$logRoot = Join-Path $testRoot 'logs'
$databasePrefix = 'dormtest_' + [Guid]::NewGuid().ToString('N').Substring(0,12)
$dotnetHome = Join-Path $env:TEMP 'codex-dotnet-home'
$nugetPackages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget\packages' }
$commonDll = Join-Path $buildRoot 'Common\Common.dll'
$originalEnvironment = @{}
$environmentValues = @{
    DOTNET_CLI_HOME = $dotnetHome
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    NUGET_PACKAGES = $nugetPackages
    DORM_JWT_SECRET = 'profile-first-test-jwt-secret-2026'
    DORM_SERVICE_SECRET = 'profile-first-test-service-secret-2026'
    DORM_MYSQL_CONNECTION = $MySqlConnection
    DORM_MYSQL_DATABASE_PREFIX = $databasePrefix
    DORM_ENABLE_TEST_FAULTS = 'true'
    HOLD_TTL_SECONDS = '86400'
    STUDENT_URL = 'http://localhost:5101'
    DORM_URL = 'http://localhost:5102'
    REGISTRATION_URL = 'http://localhost:5103'
}
foreach ($name in $environmentValues.Keys) { $originalEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }
$started = @()
$client = $null
$checks = [System.Collections.Generic.List[object]]::new()
$runCompleted = $false
$failureMessage = $null
$evidenceFile = 'mysql-profile-first-flow.json'
$evidencePath = Join-Path $root "docs\evidence\$evidenceFile"

function Build-Service([string]$name) {
    $project = Join-Path $root "services\$name\$name.csproj"
    $output = Join-Path $buildRoot $name
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    & dotnet build $project --no-restore --output $output
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $name" }
    Copy-Item -LiteralPath $commonDll -Destination (Join-Path $output 'Common.dll') -Force
}

function Invoke-Api([string]$method, [string]$url, [hashtable]$headers, [object]$body) {
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::new($method), $url)
    foreach ($entry in $headers.GetEnumerator()) { [void]$request.Headers.TryAddWithoutValidation($entry.Key, [string]$entry.Value) }
    if ($null -ne $body) {
        $json = ConvertTo-Json -InputObject $body -Depth 8 -Compress
        $request.Content = [System.Net.Http.StringContent]::new($json, [System.Text.Encoding]::UTF8, 'application/json')
    }
    $response = $client.SendAsync($request).GetAwaiter().GetResult()
    $content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $parsed = $null
    if ($content) { try { $parsed = $content | ConvertFrom-Json } catch { $parsed = $content } }
    return @{ Status = [int]$response.StatusCode; Body = $parsed }
}

function Assert-Status($result, [int]$expected, [string]$label) {
    $checks.Add([pscustomobject]@{ name = $label; expectedStatus = $expected; actualStatus = $result.Status; passed = $result.Status -eq $expected })
    if ($result.Status -ne $expected) {
        $detail = $result.Body | ConvertTo-Json -Compress -Depth 8
        throw "$label expected HTTP $expected, got $($result.Status): $detail"
    }
}

function Assert-Invariant([bool]$condition, [string]$label) {
    $checks.Add([pscustomobject]@{ name = $label; passed = $condition })
    if (-not $condition) { throw $label }
}

try {
    foreach ($name in $environmentValues.Keys) { [Environment]::SetEnvironmentVariable($name, $environmentValues[$name]) }
    New-Item -ItemType Directory -Force -Path $logRoot | Out-Null
    foreach ($service in @('Common', 'StudentService', 'DormitoryService', 'RegistrationService')) {
        & dotnet restore (Join-Path $root "services\$service\$service.csproj") --ignore-failed-sources -p:NuGetAudit=false
        if ($LASTEXITCODE -ne 0) { throw "Restore failed for $service" }
    }
    & dotnet build (Join-Path $root 'services\Common\Common.csproj') --no-restore --output (Join-Path $buildRoot 'Common')
    if ($LASTEXITCODE -ne 0) { throw 'Build failed for Common' }
    foreach ($service in @('StudentService', 'DormitoryService', 'RegistrationService')) { Build-Service $service }

    $services = @(
        @{ Name = 'StudentService'; Port = 5101 },
        @{ Name = 'DormitoryService'; Port = 5102 },
        @{ Name = 'RegistrationService'; Port = 5103 }
    )
    foreach ($service in $services) {
        $assembly = Join-Path (Join-Path $buildRoot $service.Name) ($service.Name + '.dll')
        $started += Start-Process -FilePath 'dotnet' -ArgumentList @($assembly) -WorkingDirectory $root -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $logRoot ($service.Name + '.log')) `
            -RedirectStandardError (Join-Path $logRoot ($service.Name + '.err'))
    }
    foreach ($service in $services) {
        $ready = $false
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            try { Invoke-RestMethod -Uri "http://localhost:$($service.Port)/health" -TimeoutSec 2 | Out-Null; $ready = $true; break }
            catch { Start-Sleep -Milliseconds 250 }
        }
        if (-not $ready) { throw "Service $($service.Name) failed to start; inspect $logRoot" }
    }

    $client = [System.Net.Http.HttpClient]::new()
    $base = 'http://localhost:5103/api/registrations'
    $studentLogin = Invoke-Api POST 'http://localhost:5101/api/auth/login' @{} @{ username = 'student01'; password = 'student123' }
    Assert-Status $studentLogin 200 'student login'
    $workflowAdminLogin = Invoke-Api POST 'http://localhost:5101/api/auth/login' @{} @{ username = 'admin01'; password = 'admin123' }
    Assert-Status $workflowAdminLogin 200 'administrator workflow login'
    $studentHeaders = @{ Authorization = 'Bearer ' + $studentLogin.Body.token }
    $workflowAdminHeaders = @{ Authorization = 'Bearer ' + $workflowAdminLogin.Body.token }
    $internalHeaders = @{ 'X-Service-Key' = $environmentValues.DORM_SERVICE_SECRET }
    $adminLogin = Invoke-Api POST 'http://localhost:5101/api/auth/login' @{} @{ username = 'admin01'; password = 'admin123' }
    Assert-Status $adminLogin 200 'admin login'
    $adminHeaders = @{ Authorization = 'Bearer ' + $adminLogin.Body.token }
    foreach ($endpoint in @('http://localhost:5102/api/reservations','http://localhost:5103/api/process-logs')) {
        Assert-Status (Invoke-Api GET $endpoint @{} $null) 401 "anonymous cannot list operational data $endpoint"
        Assert-Status (Invoke-Api GET $endpoint $studentHeaders $null) 403 "student cannot list operational data $endpoint"
        Assert-Status (Invoke-Api GET $endpoint $adminHeaders $null) 200 "administrator can list operational data $endpoint"
    }
    foreach($area in @(@{room='A101';gender='Nam'},@{room='A102';gender='Nam'},@{room='A201';gender='Nam'},@{room='A202';gender='Nam'},@{room='B101';gender='Nữ'},@{room='B102';gender='Nữ'},@{room='B201';gender='Nữ'},@{room='B202';gender='Nữ'},@{room='C201';gender='Nam'},@{room='C204';gender='Nữ'})) {
        $room=Invoke-Api GET "http://localhost:5102/api/rooms/ROOM-$($area.room)" @{} $null
        Assert-Invariant ($room.Status -eq 200 -and $room.Body.gender -eq $area.gender) "room $($area.room) is assigned to its designated gender area"
    }
    $buildingAreas=Invoke-Api GET 'http://localhost:5102/api/buildings' @{} $null
    Assert-Invariant ($buildingAreas.Status -eq 200 -and ($buildingAreas.Body | Where-Object buildingId -eq 'BLD-A').gender -eq 'Nam' -and ($buildingAreas.Body | Where-Object buildingId -eq 'BLD-B').gender -eq 'Nữ' -and ($buildingAreas.Body | Where-Object buildingId -eq 'BLD-C').gender -eq 'Tất cả') 'building areas restrict A to men, B to women and permit both in C'
    $initialResidences=Invoke-Api GET 'http://localhost:5102/api/reservations' $adminHeaders $null
    Assert-Invariant (@($initialResidences.Body | Where-Object status -eq 'CONFIRMED').Count -eq 12) 'MySQL-backed initial occupancy contains 12 confirmed reservations in the real API'

    $accountRoles = Invoke-Api GET 'http://localhost:5101/api/accounts' $adminHeaders $null
    Assert-Status $accountRoles 200 'administrator lists supported account roles'
    if (@($accountRoles.Body | Where-Object role -notin @('ADMIN','STUDENT')).Count -ne 0) { throw 'A removed account role remains available' }
    Assert-Status (Invoke-Api POST 'http://localhost:5101/api/auth/login' @{} @{username='manager01';password='manager123'}) 401 'removed manager demo login is unavailable on clean data'
    Assert-Status (Invoke-Api POST 'http://localhost:5101/api/accounts' $adminHeaders @{username='unsupported-role';password='password123';role='MANAGER'}) 400 'account creation rejects removed role'
    Assert-Status (Invoke-Api PUT "http://localhost:5101/api/accounts/$($adminLogin.Body.user.id)" $adminHeaders @{username='admin01';role='MANAGER';isActive=$true}) 400 'account update rejects removed role'
    Assert-Status (Invoke-Api GET 'http://localhost:5101/api/students' $studentHeaders $null) 403 'student cannot list other student profiles'
    # A correctly signed token from the former role is invalid on every service;
    # legacy accounts must log in again to receive their migrated ADMIN role.
    function Encode-TestJwtPart([byte[]]$bytes) { return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_') }
    $legacyHeader=Encode-TestJwtPart ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
    $legacyPayload=Encode-TestJwtPart ([Text.Encoding]::UTF8.GetBytes((@{sub='legacy-staff';studentId='';username='legacy-staff';role='MANAGER';exp=[DateTimeOffset]::UtcNow.AddMinutes(10).ToUnixTimeSeconds()} | ConvertTo-Json -Compress)))
    $legacySigning=$legacyHeader+'.'+$legacyPayload
    $legacyHmac=[Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($environmentValues.DORM_JWT_SECRET))
    try { $legacySignature=Encode-TestJwtPart ($legacyHmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($legacySigning))) } finally { $legacyHmac.Dispose() }
    $legacyTokenHeaders=@{Authorization='Bearer '+$legacySigning+'.'+$legacySignature}
    Assert-Status (Invoke-Api GET 'http://localhost:5101/api/students' $legacyTokenHeaders $null) 401 'student service rejects removed-role token'
    Assert-Status (Invoke-Api POST 'http://localhost:5102/api/rooms' $legacyTokenHeaders @{roomCode='REMOVED-ROLE';buildingId='BLD-A';floorNumber=1;roomType='2 người';capacity=2;price=500000}) 401 'dormitory service rejects removed-role token'
    Assert-Status (Invoke-Api GET $base $legacyTokenHeaders $null) 401 'registration service rejects removed-role token'

    $createdStudents = @()
    foreach ($number in @(1, 2)) {
        $newStudent = Invoke-Api POST 'http://localhost:5101/api/students' $adminHeaders @{ studentCode = "UNIQUE-$number"; fullName = "Unique student $number"; email = "unique$number@example.edu.vn" }
        Assert-Status $newStudent 201 "unique student creation $number"
        $createdStudents += $newStudent.Body
    }
    if ($createdStudents[0].studentId -eq $createdStudents[1].studentId) { throw 'Distinct students received the same internal identifier' }
    foreach ($student in $createdStudents) {
        $retrievedStudent = Invoke-Api GET "http://localhost:5101/api/students/$($student.studentId)" $adminHeaders $null
        Assert-Status $retrievedStudent 200 "retrieve distinct student $($student.studentCode)"
        if ($retrievedStudent.Body.studentCode -ne $student.studentCode) { throw 'Student identity resolved to another record' }
    }
    $profileUrl = "http://localhost:5101/api/students/$($createdStudents[0].studentId)"
    Assert-Status (Invoke-Api PUT $profileUrl $adminHeaders @{ studentCode = $createdStudents[0].studentCode; fullName = ' '; email = 'valid@example.edu.vn' }) 400 'reject blank profile name update'
    Assert-Status (Invoke-Api PUT $profileUrl $adminHeaders @{ studentCode = $createdStudents[1].studentCode; fullName = 'Valid Name'; email = 'valid@example.edu.vn' }) 409 'reject duplicate student code update'
    Assert-Status (Invoke-Api PUT $profileUrl $adminHeaders @{ studentCode = $createdStudents[0].studentCode; fullName = 'Updated Name'; email = 'updated@example.edu.vn'; phone = '0901234567'; address = 'Updated address' }) 200 'valid profile contact update'

    $directHold = Invoke-Api POST 'http://localhost:5102/api/rooms/ROOM-A101/reserve' $studentHeaders @{ studentId = 'SV001'; requestId = 'BYPASS-CHECK' }
    Assert-Status $directHold 401 'direct room hold bypass'
    $missingGenderHold = Invoke-Api POST 'http://localhost:5102/api/rooms/ROOM-A101/reserve' $internalHeaders @{ studentId = 'SV001'; requestId = 'MISSING-GENDER' }
    Assert-Status $missingGenderHold 409 'internal room hold requires verified gender'
    Assert-Invariant ($missingGenderHold.Body.code -eq 'STUDENT_GENDER_REQUIRED') 'room hold rejects missing student gender'
    $wrongGenderHold = Invoke-Api POST 'http://localhost:5102/api/rooms/ROOM-A101/reserve' $internalHeaders @{ studentId = 'SV001'; requestId = 'WRONG-GENDER'; gender = 'Nữ' }
    Assert-Status $wrongGenderHold 409 'internal room hold rejects mismatched gender'
    Assert-Invariant ($wrongGenderHold.Body.code -eq 'GENDER_MISMATCH') 'room hold rejects gender that does not match the room'
    $beforeRoom = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null).Body

    $createHeaders = $studentHeaders.Clone(); $createHeaders['Idempotency-Key'] = 'create-profile-first-001'
    $applicationDetails = @{
        email='application@example.edu.vn'; phone='090 123 4567'; address='12 Pho Hai Ba Trung, Ha Noi'
        emergencyContactName='Nguyen Thi An'; emergencyContactPhone='091.234.5678'; emergencyRelationship='Me'
        semester='Hoc ky 2, nam hoc 2026-2027'; reason='Gia dinh o xa, can noi o on dinh de hoc tap.'
        specialNeeds='Uu tien tang thap neu con phong.'; declarationAccepted=$true
    }
    $applicationBody = @{ studentId = 'SV001'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'flow check'; applicationDetails=$applicationDetails }
    $invalidDetails = @(
        @{field='email';value='not-an-email'}, @{field='phone';value='123'}, @{field='address';value=' '}
        @{field='emergencyContactName';value=' '}, @{field='emergencyContactPhone';value='0123'}
        @{field='emergencyRelationship';value=''}, @{field='semester';value=' '}
        @{field='reason';value='too short'}, @{field='reason';value=('x'*501)}
        @{field='specialNeeds';value=('x'*301)}, @{field='declarationAccepted';value=$false}
    )
    foreach ($invalid in $invalidDetails) {
        $invalidBody=$applicationBody.Clone(); $invalidBody.applicationDetails=$applicationDetails.Clone()
        $invalidBody.applicationDetails[$invalid.field]=$invalid.value
        Assert-Status (Invoke-Api POST $base $createHeaders $invalidBody) 400 "form rejects invalid $($invalid.field) length=$(([string]$invalid.value).Length)"
    }
    $equalDates=$applicationBody.Clone(); $equalDates.endDate=$equalDates.startDate
    Assert-Status (Invoke-Api POST $base $createHeaders $equalDates) 400 'form rejects same-day end date'
    $created = Invoke-Api POST $base $createHeaders $applicationBody
    Assert-Status $created 201 'create'
    Assert-Invariant ($created.Body.applicationDetails.phone -eq '0901234567' -and $created.Body.applicationDetails.emergencyContactPhone -eq '0912345678') 'submitted contact phones normalize spaces and dots'
    Assert-Invariant ($created.Body.applicationDetails.reason -eq $applicationDetails.reason -and $created.Body.applicationDetails.declarationAccepted -eq $true) 'submitted reason and declaration are returned as application snapshot'
    if ($created.Body.status -ne 'PENDING' -or $null -ne $created.Body.roomId) { throw 'New registration must be PENDING with no room' }
    $afterCreateRoom = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null).Body
    if ($afterCreateRoom.reservedSlots -ne $beforeRoom.reservedSlots) { throw 'Creating a registration must not reserve a room' }
    $replayedCreate = Invoke-Api POST $base $createHeaders $applicationBody
    Assert-Status $replayedCreate 201 'same create key replay'
    if ($replayedCreate.Body.registrationId -ne $created.Body.registrationId) { throw 'Create replay created a duplicate registration' }
    $changedCreate = Invoke-Api POST $base $createHeaders @{ studentId = 'SV001'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'different body' }
    Assert-Status $changedCreate 409 'same create key conflicting body'
    $changedDetails=$applicationBody.Clone(); $changedDetails.applicationDetails=$applicationDetails.Clone()
    $changedDetails.applicationDetails.specialNeeds='Changed needs with the same request key'
    $conflictingDetails=Invoke-Api POST $base $createHeaders $changedDetails
    Assert-Status $conflictingDetails 409 'same create key conflicting application snapshot'
    Assert-Invariant ($conflictingDetails.Body.code -eq 'IDEMPOTENCY_CONFLICT') 'changed snapshot is an idempotency conflict'

    $id = $created.Body.registrationId
    $applicationRead=Invoke-Api GET "$base/$id" $studentHeaders $null
    Assert-Status $applicationRead 200 'read submitted application details'
    Assert-Invariant ($applicationRead.Body.applicationDetails.semester -eq $applicationDetails.semester -and $applicationRead.Body.applicationDetails.emergencyContactName -eq $applicationDetails.emergencyContactName) 'submitted semester and emergency contact persist'
    $profileBefore=(Invoke-Api GET 'http://localhost:5101/api/students/SV001' $studentHeaders $null).Body
    Assert-Invariant ($profileBefore.email -ne $applicationDetails.email) 'submitting a contact snapshot does not modify Student-owned profile'
    $laterProfile=@{
        studentCode=$profileBefore.studentCode;fullName=$profileBefore.fullName;dateOfBirth=$profileBefore.dateOfBirth
        gender=$profileBefore.gender;email='changed-later@example.edu.vn';phone='0987654321'
        className=$profileBefore.className;faculty=$profileBefore.faculty;address='Updated after submission'
    }
    Assert-Status (Invoke-Api PUT 'http://localhost:5101/api/students/SV001' $studentHeaders $laterProfile) 200 'update student contact after application submission'
    $snapshotAfterProfile=Invoke-Api GET "$base/$id" $studentHeaders $null
    Assert-Status $snapshotAfterProfile 200 'read application after student profile change'
    Assert-Invariant ($snapshotAfterProfile.Body.applicationDetails.email -eq $applicationDetails.email -and $snapshotAfterProfile.Body.applicationDetails.address -eq $applicationDetails.address) 'later Student profile edits leave submitted application snapshot unchanged'
    $earlySelection = Invoke-Api PUT "$base/$id/select-room" $studentHeaders @{ roomId = 'ROOM-A101' }
    Assert-Status $earlySelection 409 'selection before approval'
    Assert-Status (Invoke-Api PUT "$base/$id/approve" $workflowAdminHeaders @{reason=('x'*501)}) 400 'approval note enforces maximum length'
    $approvalNote='Ho so day du, duoc chon phong trong dot dang ky.'
    $approved = Invoke-Api PUT "$base/$id/approve" $workflowAdminHeaders @{reason=$approvalNote}
    Assert-Status $approved 200 'approve'
    if ($approved.Body.status -ne 'APPROVED' -or $null -ne $approved.Body.roomId) { throw 'Approval must not allocate or reserve a room' }
    $maleWrongAreaHeaders = $studentHeaders.Clone(); $maleWrongAreaHeaders['Idempotency-Key'] = 'male-wrong-area'
    $maleWrongArea = Invoke-Api PUT "$base/$id/select-room" $maleWrongAreaHeaders @{ roomId = 'ROOM-B102' }
    Assert-Status $maleWrongArea 409 'male student cannot select a female room area'
    Assert-Invariant ($maleWrongArea.Body.code -eq 'GENDER_MISMATCH') 'male room selection identifies the gender-area mismatch'
    $reviewHistory=Invoke-Api GET "$base/$id/history" $studentHeaders $null
    Assert-Status $reviewHistory 200 'owning student reads approval history'
    $savedReview=@($reviewHistory.Body | Where-Object newStatus -eq 'APPROVED')
    Assert-Invariant ($savedReview.Count -eq 1 -and $savedReview[0].reason -eq $approvalNote -and $savedReview[0].changedBy -eq 'admin01' -and $savedReview[0].correlationId -eq $created.Body.correlationId) 'approval history retains actual note, actor and correlation'

    $selectHeaders = $studentHeaders.Clone(); $selectHeaders['Idempotency-Key'] = 'select-profile-first-001'
    $selectHeaders['X-Test-Saga-Completion-Save-Failure'] = 'true'
    $held = Invoke-Api PUT "$base/$id/select-room" $selectHeaders @{ roomId = 'ROOM-A101' }
    Assert-Status $held 200 'select room despite final journal marker failure'
    if ($held.Body.status -ne 'ROOM_HELD' -or -not $held.Body.reservationRequestId) { throw 'Selection must create ROOM_HELD with reservationRequestId' }
    $heldRoom = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null).Body
    if ($heldRoom.reservedSlots -ne 1 -or $heldRoom.occupiedSlots -ne 0) { throw 'Selected room must be held, not occupied' }
    $occupiedAreaChange = Invoke-Api PUT 'http://localhost:5102/api/rooms/ROOM-A101' $workflowAdminHeaders @{
        roomCode=$heldRoom.roomCode;buildingId=$heldRoom.buildingId;floorNumber=$heldRoom.floorNumber
        roomType=$heldRoom.roomType;capacity=$heldRoom.capacity;price=$heldRoom.price;status=$heldRoom.status
        gender='Nữ'
    }
    Assert-Status $occupiedAreaChange 409 'cannot assign a female room to the male-only building A'
    Assert-Invariant ($occupiedAreaChange.Body.code -eq 'BUILDING_GENDER_MISMATCH') 'room assignment cannot override its building gender'
    $durableHold = Invoke-Api GET "http://localhost:5102/api/reservations/$($held.Body.reservationRequestId)" $studentHeaders $null
    Assert-Status $durableHold 200 'remote hold after journal marker failure'
    if ($durableHold.Body.status -ne 'HELD') { throw 'Final saga-marker failure compensated a committed room selection' }
    Assert-Status (Invoke-Api POST "$base/reconcile" $workflowAdminHeaders $null) 200 'journal marker reconciliation'
    $operationalReservations=Invoke-Api GET 'http://localhost:5102/api/reservations' $adminHeaders $null
    Assert-Status $operationalReservations 200 'administrator lists persisted reservations after hold'
    Assert-Invariant (@($operationalReservations.Body | Where-Object { $_.requestId -eq $held.Body.reservationRequestId -and $_.status -eq 'HELD' }).Count -eq 1) 'reservation list contains the actual saved hold once'
    $operationalLogs=Invoke-Api GET 'http://localhost:5103/api/process-logs' $adminHeaders $null
    Assert-Status $operationalLogs 200 'administrator lists persisted saga journal after hold'
    $savedOperation=@($operationalLogs.Body | Where-Object { $_.registrationId -eq $id -and $_.action -eq 'SELECT_ROOM' })
    Assert-Invariant ($savedOperation.Count -eq 1 -and $savedOperation[0].reservationRequestId -eq $held.Body.reservationRequestId -and $savedOperation[0].correlationId -eq $created.Body.correlationId) 'process list carries actual registration, reservation and correlation identifiers'
    $durableSelection = Invoke-Api GET "$base/$id" $studentHeaders $null
    Assert-Status $durableSelection 200 'registration after journal marker reconciliation'
    if ($durableSelection.Body.status -ne 'ROOM_HELD' -or $durableSelection.Body.reservationRequestId -ne $held.Body.reservationRequestId) { throw 'Journal marker reconciliation changed the committed hold' }
    $replayedSelect = Invoke-Api PUT "$base/$id/select-room" $selectHeaders @{ roomId = 'ROOM-A101' }
    Assert-Status $replayedSelect 200 'same select key replay'
    if ($replayedSelect.Body.reservationRequestId -ne $held.Body.reservationRequestId) { throw 'Room selection replay created a duplicate hold' }
    $changedSelect = Invoke-Api PUT "$base/$id/select-room" $selectHeaders @{ roomId = 'ROOM-B102' }
    Assert-Status $changedSelect 409 'same select key conflicting body'
    $cancelHeld = Invoke-Api PUT "$base/$id/cancel" $studentHeaders $null
    Assert-Status $cancelHeld 409 'cancel held registration'
    $anonymousReservation = Invoke-Api GET "http://localhost:5102/api/reservations/$($held.Body.reservationRequestId)" @{} $null
    Assert-Status $anonymousReservation 401 'anonymous reservation access'
    $allocated = Invoke-Api PUT "$base/$id/confirm-room" $studentHeaders $null
    Assert-Status $allocated 200 'confirm room'
    if ($allocated.Body.status -ne 'ALLOCATED') { throw 'Confirmed accommodation must be ALLOCATED' }
    $finalRoom = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null).Body
    if ($finalRoom.reservedSlots -ne 0 -or $finalRoom.occupiedSlots -ne 1) { throw 'Confirmation must move the room counts to occupied' }
    $history = Invoke-Api GET "$base/$id/history" $studentHeaders $null
    Assert-Status $history 200 'registration history access'
    if ($history.Body.Count -lt 4) { throw 'Expected submission, approval, hold, and confirmation history rows' }
    $repeatedConfirmation = Invoke-Api PUT "$base/$id/confirm-room" $studentHeaders $null
    Assert-Status $repeatedConfirmation 200 'confirmation replay'
    $afterRepeatedConfirmation = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null).Body
    if ($afterRepeatedConfirmation.occupiedSlots -ne 1) { throw 'Confirmation replay duplicated occupancy' }

    # The second workflow reuses Student + Registration: submit a profile and cancel it.
    $secondHeaders = $workflowAdminHeaders.Clone(); $secondHeaders['Idempotency-Key'] = 'create-cancel-002'
    $second = Invoke-Api POST $base $secondHeaders @{ studentId = 'SV002'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'cancellation flow' }
    Assert-Status $second 201 'second workflow create'
    $cancelled = Invoke-Api PUT "$base/$($second.Body.registrationId)/cancel" $workflowAdminHeaders $null
    Assert-Status $cancelled 200 'cancel pending profile'
    if ($cancelled.Body.status -ne 'CANCELLED') { throw 'Pending profile cancellation did not complete' }

    $failedCreateHeaders = $workflowAdminHeaders.Clone()
    $failedCreateHeaders['Idempotency-Key'] = 'create-history-rollback'
    $failedCreateHeaders['X-Test-Create-Idempotency-Save-Failure'] = 'true'
    $failedCreate = Invoke-Api POST $base $failedCreateHeaders @{ studentId = 'SV002'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'create rollback' }
    Assert-Status $failedCreate 500 'create idempotency persistence failure after saved history'
    $afterFailedCreate = Invoke-Api GET $base $workflowAdminHeaders $null
    Assert-Status $afterFailedCreate 200 'registrations after create rollback'
    if (@($afterFailedCreate.Body | Where-Object { $_.studentId -eq 'SV002' }).Count -ne 1) { throw 'Failed create left an extra registration' }
    $retryCreateHeaders = $workflowAdminHeaders.Clone(); $retryCreateHeaders['Idempotency-Key'] = 'create-history-rollback'
    $retryCreate = Invoke-Api POST $base $retryCreateHeaders @{ studentId = 'SV002'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'create rollback' }
    Assert-Status $retryCreate 201 'create same key after rolled back persistence failure'
    Assert-Status (Invoke-Api PUT "$base/$($retryCreate.Body.registrationId)/cancel" $workflowAdminHeaders $null) 200 'cancel retried profile'
    $rejectHeaders=$workflowAdminHeaders.Clone();$rejectHeaders['Idempotency-Key']='create-rejection-example'
    $rejectApplication=Invoke-Api POST $base $rejectHeaders @{studentId='SV002';startDate='2027-01-01';endDate='2027-06-30'}
    Assert-Status $rejectApplication 201 'create profile for rejection review'
    $rejectUrl="$base/$($rejectApplication.Body.registrationId)/reject"
    Assert-Status (Invoke-Api PUT $rejectUrl $workflowAdminHeaders @{}) 400 'rejection requires a reason'
    Assert-Status (Invoke-Api PUT $rejectUrl $workflowAdminHeaders @{reason='bad'}) 400 'rejection requires meaningful reason length'
    $rejectionNote='Can bo sung thong tin lien he nguoi giam ho.'
    Assert-Status (Invoke-Api PUT $rejectUrl $workflowAdminHeaders @{reason=$rejectionNote}) 200 'reject profile with actual administrator reason'
    $rejectionHistory=Invoke-Api GET "$base/$($rejectApplication.Body.registrationId)/history" $workflowAdminHeaders $null
    Assert-Status $rejectionHistory 200 'read rejected profile history'
    Assert-Invariant (@($rejectionHistory.Body | Where-Object { $_.newStatus -eq 'REJECTED' -and $_.reason -eq $rejectionNote -and $_.changedBy -eq 'admin01' }).Count -eq 1) 'rejection history retains the actual reason and administrator'

    $newAccount = Invoke-Api POST 'http://localhost:5101/api/accounts' $adminHeaders @{ username = 'student02-test'; password = 'student234'; role = 'STUDENT'; studentId = 'SV002'; isActive = $true }
    Assert-Status $newAccount 201 'create additional student account'
    $accountUrl = "http://localhost:5101/api/accounts/$($newAccount.Body.accountId)"
    foreach ($invalidName in @($null, '   ')) {
        Assert-Status (Invoke-Api PUT $accountUrl $adminHeaders @{ username = $invalidName; role = 'STUDENT'; studentId = 'SV002'; isActive = $true }) 400 'reject empty account username update'
    }
    Assert-Status (Invoke-Api PUT $accountUrl $adminHeaders @{ username = 'student02-test'; role = 'STUDENT'; studentId = 'MISSING'; isActive = $true }) 400 'reject missing student account reference update'
    Assert-Status (Invoke-Api PUT $accountUrl $adminHeaders @{ username = 'student02-test'; role = 'OTHER'; studentId = 'SV002'; isActive = $true }) 400 'reject invalid account role update'
    Assert-Status (Invoke-Api PUT $accountUrl $adminHeaders @{ username = 'student02-test'; role = 'STUDENT'; password = 'short'; studentId = 'SV002'; isActive = $true }) 400 'reject short updated account password'
    Assert-Status (Invoke-Api PUT $accountUrl $adminHeaders @{ username = 'student02-test'; role = 'STUDENT'; studentId = 'SV002'; isActive = $true }) 200 'valid account update preserves omitted password'
    $secondLogin = Invoke-Api POST 'http://localhost:5101/api/auth/login' @{} @{ username = 'student02-test'; password = 'student234' }
    Assert-Status $secondLogin 200 'second student login'
    $secondStudentHeaders = @{ Authorization = 'Bearer ' + $secondLogin.Body.token }
    $foreignConfirmation = Invoke-Api PUT "$base/$id/confirm-room" $secondStudentHeaders $null
    Assert-Status $foreignConfirmation 403 'foreign student confirmation'

    $secondCreateHeaders = $secondStudentHeaders.Clone(); $secondCreateHeaders['Idempotency-Key'] = 'create-fault-demo'
    $faultRegistration = Invoke-Api POST $base $secondCreateHeaders @{ studentId = 'SV002'; startDate = '2027-01-01'; endDate = '2027-06-30'; note = 'fault demonstration' }
    Assert-Status $faultRegistration 201 'fault demonstration create'
    $faultId = $faultRegistration.Body.registrationId
    Assert-Status (Invoke-Api PUT "$base/$faultId/approve" $workflowAdminHeaders $null) 200 'fault demonstration approve'
    $femaleWrongAreaHeaders = $secondStudentHeaders.Clone(); $femaleWrongAreaHeaders['Idempotency-Key'] = 'female-wrong-area'
    $femaleWrongArea = Invoke-Api PUT "$base/$faultId/select-room" $femaleWrongAreaHeaders @{ roomId = 'ROOM-A101' }
    Assert-Status $femaleWrongArea 409 'female student cannot select a male room area'
    Assert-Invariant ($femaleWrongArea.Body.code -eq 'GENDER_MISMATCH') 'female room selection identifies the gender-area mismatch'

    $saveFailureHeaders = $secondStudentHeaders.Clone()
    $saveFailureHeaders['Idempotency-Key'] = 'select-save-failure'
    $saveFailureHeaders['X-Test-Registration-Save-Failure'] = 'true'
    $saveFailure = Invoke-Api PUT "$base/$faultId/select-room" $saveFailureHeaders @{ roomId = 'ROOM-B102' }
    Assert-Status $saveFailure 500 'injected registration persistence failure'
    $afterCompensation = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-B102' @{} $null).Body
    if ($afterCompensation.reservedSlots -ne 0 -or $afterCompensation.occupiedSlots -ne 0) { throw 'Compensation did not release the remote hold' }
    $registrationAfterCompensation = (Invoke-Api GET "$base/$faultId" $secondStudentHeaders $null).Body
    if ($registrationAfterCompensation.status -ne 'APPROVED') { throw 'Compensation did not preserve room selection eligibility' }

    $slowHeaders = $secondStudentHeaders.Clone()
    $slowHeaders['Idempotency-Key'] = 'select-slow-response'
    $slowHeaders['X-Test-Reserve-Delay-Ms'] = '7000'
    $slowResponse = Invoke-Api PUT "$base/$faultId/select-room" $slowHeaders @{ roomId = 'ROOM-B102' }
    Assert-Status $slowResponse 504 'slow committed reserve response'
    if ($slowResponse.Body.code -ne 'HOLD_OUTCOME_UNKNOWN') { throw 'Timeout did not identify an ambiguous outcome' }
    Assert-Status (Invoke-Api POST "$base/reconcile" $workflowAdminHeaders $null) 200 'timeout reconciliation'
    $recovered = (Invoke-Api GET "$base/$faultId" $secondStudentHeaders $null).Body
    if ($recovered.status -ne 'ROOM_HELD' -or -not $recovered.reservationRequestId) { throw 'Reconciliation did not recover the committed hold' }
    $slowReplayHeaders = $secondStudentHeaders.Clone(); $slowReplayHeaders['Idempotency-Key'] = 'select-slow-response'
    $recoveredReplay = Invoke-Api PUT "$base/$faultId/select-room" $slowReplayHeaders @{ roomId = 'ROOM-B102' }
    Assert-Status $recoveredReplay 200 'timeout key replay'
    if ($recoveredReplay.Body.reservationRequestId -ne $recovered.reservationRequestId) { throw 'Timeout retry created a different hold' }
    $afterSlow = (Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-B102' @{} $null).Body
    if ($afterSlow.reservedSlots -ne 1) { throw 'Timeout reconciliation duplicated room slots' }

    # Release only through backend credentials to set up the expiry demonstration.
    Assert-Status (Invoke-Api POST 'http://localhost:5102/api/rooms/ROOM-B102/release' $internalHeaders @{ studentId = 'SV002'; requestId = $recovered.reservationRequestId }) 200 'test setup release'
    Assert-Status (Invoke-Api POST "$base/reconcile" $workflowAdminHeaders $null) 200 'released hold reconciliation'
    $expiryHeaders = $secondStudentHeaders.Clone()
    $expiryHeaders['Idempotency-Key'] = 'select-short-expiry'
    $expiryHeaders['X-Test-Hold-Seconds'] = '1'
    Assert-Status (Invoke-Api PUT "$base/$faultId/select-room" $expiryHeaders @{ roomId = 'ROOM-B102' }) 200 'short hold selection'
    Start-Sleep -Milliseconds 1250
    Assert-Status (Invoke-Api POST "$base/reconcile" $workflowAdminHeaders $null) 200 'expired hold reconciliation'
    $afterExpiry = (Invoke-Api GET "$base/$faultId" $secondStudentHeaders $null).Body
    if ($afterExpiry.status -ne 'APPROVED' -or $null -ne $afterExpiry.roomId) { throw 'Expired hold did not reopen room selection' }

    $oneSlot = Invoke-Api POST 'http://localhost:5102/api/rooms' $workflowAdminHeaders @{ roomCode = 'RACE-ONE'; buildingId = 'BLD-A'; floorNumber = 1; roomType = '1 person'; capacity = 1; price = 500000; status = 'ACTIVE'; gender='Nam' }
    Assert-Status $oneSlot 201 'one slot race room'
    $raceTasks = @()
    foreach ($number in @(1, 2)) {
        $raceRequest = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "http://localhost:5102/api/rooms/$($oneSlot.Body.roomId)/reserve")
        [void]$raceRequest.Headers.TryAddWithoutValidation('X-Service-Key', $environmentValues.DORM_SERVICE_SECRET)
        $raceJson = @{ studentId = "RACE-$number"; requestId = "RACE-REQUEST-$number"; gender = 'Nam' } | ConvertTo-Json -Compress
        $raceRequest.Content = [System.Net.Http.StringContent]::new($raceJson, [System.Text.Encoding]::UTF8, 'application/json')
        $raceTasks += $client.SendAsync($raceRequest)
    }
    $raceStatuses = @($raceTasks | ForEach-Object { [int]$_.GetAwaiter().GetResult().StatusCode }) | Sort-Object
    if (($raceStatuses -join ',') -ne '201,409') { throw "Expected one winner and one full-room conflict; got $($raceStatuses -join ',')" }
    $raceRoom = (Invoke-Api GET "http://localhost:5102/api/rooms/$($oneSlot.Body.roomId)" @{} $null).Body
    if ($raceRoom.reservedSlots -ne 1 -or $raceRoom.availableSlots -ne 0) { throw 'Concurrent requests overbooked the last room slot' }

    # Both supported stores must preserve the submitted snapshot and operational
    # records when all three service processes restart.
    . {
        foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force } }
        $started = @()
        foreach ($service in $services) {
            $assembly = Join-Path (Join-Path $buildRoot $service.Name) ($service.Name + '.dll')
            $started += Start-Process -FilePath 'dotnet' -ArgumentList @($assembly) -WorkingDirectory $root -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput (Join-Path $logRoot ($service.Name + '.restart.log')) `
                -RedirectStandardError (Join-Path $logRoot ($service.Name + '.restart.err'))
        }
        foreach ($service in $services) {
            $ready = $false
            for ($attempt = 0; $attempt -lt 40; $attempt++) {
                try { Invoke-RestMethod -Uri "http://localhost:$($service.Port)/health" -TimeoutSec 2 | Out-Null; $ready = $true; break }
                catch { Start-Sleep -Milliseconds 250 }
            }
            if (-not $ready) { throw "Restarted $($service.Name) failed to become ready" }
        }
        $persistentRegistration = Invoke-Api GET "$base/$id" $studentHeaders $null
        Assert-Status $persistentRegistration 200 'registration after process restart'
        if ($persistentRegistration.Body.status -ne 'ALLOCATED' -or $persistentRegistration.Body.studentId -ne 'SV001') { throw 'Registration did not survive the restart' }
        Assert-Invariant ($persistentRegistration.Body.applicationDetails.email -eq $applicationDetails.email -and $persistentRegistration.Body.applicationDetails.specialNeeds -eq $applicationDetails.specialNeeds -and $persistentRegistration.Body.applicationDetails.declarationAccepted -eq $true) 'application snapshot survives all service process restarts'
        $persistentRoom = Invoke-Api GET 'http://localhost:5102/api/rooms/ROOM-A101' @{} $null
        Assert-Status $persistentRoom 200 'room after process restart'
        if ($persistentRoom.Body.occupiedSlots -ne 1 -or $persistentRoom.Body.reservedSlots -ne 0) { throw 'Room counters were not reconstructed from saved reservations' }
        $persistentHistory = Invoke-Api GET "$base/$id/history" $studentHeaders $null
        Assert-Status $persistentHistory 200 'history after process restart'
        if ($persistentHistory.Body.Count -lt 4) { throw 'History did not survive restart' }
        Assert-Invariant (@($persistentHistory.Body | Where-Object { $_.newStatus -eq 'APPROVED' -and $_.reason -eq $approvalNote -and $_.changedBy -eq 'admin01' }).Count -eq 1) 'actual approval note and actor survive process restart'
        $persistentReservations=Invoke-Api GET 'http://localhost:5102/api/reservations' $adminHeaders $null
        Assert-Status $persistentReservations 200 'operational reservations after process restart'
        Assert-Invariant (@($persistentReservations.Body | Where-Object { $_.requestId -eq $held.Body.reservationRequestId -and $_.status -eq 'CONFIRMED' }).Count -eq 1) 'confirmed reservation remains in operational list after restart'
        $persistentLogs=Invoke-Api GET 'http://localhost:5103/api/process-logs' $adminHeaders $null
        Assert-Status $persistentLogs 200 'operational saga journal after process restart'
        Assert-Invariant (@($persistentLogs.Body | Where-Object { $_.registrationId -eq $id -and $_.action -eq 'SELECT_ROOM' -and $_.correlationId -eq $created.Body.correlationId }).Count -eq 1) 'saved process journal correlation survives restart'
        Write-Output 'PASS: registration snapshot, history, reservation lists and journal survive all three service process restarts.'
    }

    Write-Output 'PASS: submit, administrator approval, student selection/confirmation, service reuse and cancellation.'
    Write-Output 'PASS: direct hold bypass, anonymous reservation access, replay, conflicting keys, occupancy, history and state guards.'
    Write-Output 'PASS: saved-hold compensation, ambiguous timeout reconciliation, stable retry, expiry/reselection and concurrent last-slot protection.'
    Write-Output "Test evidence directory: $testRoot"
    $runCompleted = $true
}
catch {
    $failureMessage = $_.Exception.Message
    throw
}
finally {
    if ($null -ne $client) { $client.Dispose() }
    foreach ($process in $started) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue } }
    if (Test-Path -LiteralPath (Join-Path $buildRoot 'StudentService\MySqlConnector.dll')) {
        try {
            [void][Reflection.Assembly]::LoadFrom((Join-Path $buildRoot 'StudentService\MySqlConnector.dll'))
            $builderType=[type]::GetType('MySqlConnector.MySqlConnectionStringBuilder, MySqlConnector',$true)
            $builder=[Activator]::CreateInstance($builderType,@($MySqlConnection))
            $builder.Database=''
            $connectionType=[type]::GetType('MySqlConnector.MySqlConnection, MySqlConnector',$true)
            $cleanupConnection=[Activator]::CreateInstance($connectionType,@($builder.ConnectionString))
            try {
                $cleanupConnection.Open()
                foreach($database in @('student_db','dormitory_db','registration_db')) {
                    $command=$cleanupConnection.CreateCommand()
                    try { $command.CommandText='DROP DATABASE IF EXISTS `' + $databasePrefix + '_' + $database + '`'; [void]$command.ExecuteNonQuery() }
                    finally { $command.Dispose() }
                }
            } finally { $cleanupConnection.Dispose() }
        } catch { Write-Warning 'Không dọn được cơ sở dữ liệu kiểm thử tạm; hãy kiểm tra MySQL và tự xóa các database có tiền tố dormtest_.' }
    }
    foreach ($name in $environmentValues.Keys) { [Environment]::SetEnvironmentVariable($name, $originalEnvironment[$name]) }
    New-Item -ItemType Directory -Force -Path (Split-Path $evidencePath -Parent) | Out-Null
    [pscustomobject]@{
        script = 'tests/backend/profile-first-flow.ps1'
        timestampUtc = [DateTime]::UtcNow.ToString('o')
        storage = 'MySQL; temporary prefixed databases removed after the run'
        runCompleted = $runCompleted
        passed = @($checks | Where-Object passed).Count
        total = $checks.Count
        failure = $failureMessage
        tests = @($checks)
        verifiedInvariants = @(
            'Submitting or approving a profile does not hold or occupy a room.'
            'Only the approved owning student selects a room; confirmation rejects a different student.'
            'Idempotency retries preserve registration and reservation identifiers.'
            'ReservedSlots changes to OccupiedSlots once on confirmation.'
            'A failed local save compensates the previously committed room hold.'
            'A delayed committed response returns an ambiguous timeout and reconciles to the same hold.'
            'Released or expired holds reopen selection without adding occupancy.'
            'Two concurrent internal requests for one remaining slot produce one 201 and one 409.'
            'A final saga journal marker failure preserves the committed hold and idempotent response.'
            'Failed creation rolls back the registration and saved submission history; the same key can be retried.'
            'Distinct student identities resolve independently; invalid account updates do not break login.'
            'Only ADMIN and STUDENT are accepted; removed-role tokens cannot access protected endpoints in any service.'
            'Three-step form details are validated, stored as an immutable submitted snapshot, and included in idempotency conflicts.'
            'Operational lists require ADMIN and expose actual persisted reservations and correlated saga journals.'
            'Application details and operational records survive process restart in MySQL-backed stores.'
            'Administrator approval notes and required rejection reasons remain visible in the persisted review history.'
        )
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $evidencePath -Encoding utf8
    Write-Output "Sanitized test report: $evidencePath"
}
