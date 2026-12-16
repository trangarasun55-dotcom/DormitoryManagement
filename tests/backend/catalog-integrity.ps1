$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$checks = [System.Collections.Generic.List[object]]::new()
$evidencePath = Join-Path $root 'docs\evidence\catalog-integrity.json'

function Assert-That([bool]$condition, [string]$name) {
    $checks.Add([pscustomobject]@{ name=$name; passed=$condition })
    if (-not $condition) { throw $name }
}

$completed = $false
$failure = $null
try {
    $students = @(Get-Content (Join-Path $root 'data/seed/student/students.json') -Raw | ConvertFrom-Json)
    $accounts = @(Get-Content (Join-Path $root 'data/seed/student/accounts.json') -Raw | ConvertFrom-Json)
    $buildings = @(Get-Content (Join-Path $root 'data/seed/dormitory/buildings.json') -Raw | ConvertFrom-Json)
    $rooms = @(Get-Content (Join-Path $root 'data/seed/dormitory/rooms.json') -Raw | ConvertFrom-Json)
    $reservations = @(Get-Content (Join-Path $root 'data/seed/dormitory/reservations.json') -Raw | ConvertFrom-Json)
    $registrations = @(Get-Content (Join-Path $root 'data/seed/registration/registrations.json') -Raw | ConvertFrom-Json)
    $history = @(Get-Content (Join-Path $root 'data/seed/registration/history.json') -Raw | ConvertFrom-Json)
    $idempotency = @(Get-Content (Join-Path $root 'data/seed/registration/idempotency.json') -Raw | ConvertFrom-Json)
    $journal = @(Get-Content (Join-Path $root 'data/seed/registration/journal.json') -Raw | ConvertFrom-Json)

    Assert-That ($students.Count -eq 200) 'Catalog contains exactly 200 synthetic students'
    Assert-That (@($students | Where-Object gender -eq 'Nam').Count -eq 100 -and @($students | Where-Object gender -eq 'Nữ').Count -eq 100) 'Catalog keeps exactly 100 male and 100 female students'
    Assert-That (@($students.studentId | Select-Object -Unique).Count -eq 200) 'Student IDs are unique'
    Assert-That (@($students.studentCode | Select-Object -Unique).Count -eq 200) 'Student codes are unique'
    Assert-That (@($students | Where-Object { [string]::IsNullOrWhiteSpace($_.fullName) -or [string]::IsNullOrWhiteSpace($_.email) }).Count -eq 0) 'Every student seed has a name and email'
    Assert-That ($accounts.Count -eq 3) 'Seed includes the two student accounts and administrator account'
    Assert-That (@($accounts | Where-Object role -notin @('ADMIN','STUDENT')).Count -eq 0) 'Seed uses only the ADMIN and STUDENT roles'
    Assert-That (@($accounts.username | Select-Object -Unique).Count -eq $accounts.Count) 'Account usernames are unique'
    Assert-That (@($accounts | Where-Object { $_.role -eq 'STUDENT' -and $_.studentId -notin $students.studentId }).Count -eq 0) 'Every student account links to a seeded student'
    Assert-That (@($accounts | Where-Object { $_.role -eq 'ADMIN' -and $_.studentId }).Count -eq 0) 'Administrator account is not attached to a student record'

    Assert-That ($buildings.Count -eq 3) 'Catalog contains three buildings'
    Assert-That (@($buildings.buildingId | Select-Object -Unique).Count -eq 3) 'Building IDs are unique'
    Assert-That (@($buildings.imageUrl | Select-Object -Unique).Count -eq 3) 'Each building uses a distinct cover image'
    Assert-That (@($buildings | Where-Object { $relative=$_.imageUrl.TrimStart('/').Replace('/',[IO.Path]::DirectorySeparatorChar); -not (Test-Path (Join-Path $root (Join-Path 'web' $relative))) }).Count -eq 0) 'All building image paths exist in the web assets'
    Assert-That ($rooms.Count -eq 54) 'Catalog contains 54 rooms'
    Assert-That (@($rooms | Where-Object gender -eq 'Nam').Count -eq 27 -and @($rooms | Where-Object gender -eq 'Nữ').Count -eq 27) 'Room areas are split evenly between male and female students'
    Assert-That (@($rooms.roomId | Select-Object -Unique).Count -eq 54) 'Room IDs are unique'
    Assert-That (@($rooms.roomCode | Select-Object -Unique).Count -eq 54) 'Room codes are unique'
    Assert-That (@($rooms.imageUrl | Select-Object -Unique).Count -eq 54) 'Every room points to a distinct illustration'
    Assert-That (@($rooms | Where-Object { $relative=$_.imageUrl.TrimStart('/').Replace('/',[IO.Path]::DirectorySeparatorChar); -not (Test-Path (Join-Path $root (Join-Path 'web' $relative))) }).Count -eq 0) 'All room image paths exist in the web assets'
    Assert-That (@($rooms | Where-Object { [string]::IsNullOrWhiteSpace($_.description) -or $_.areaSqm -le 0 -or $_.amenities.Count -eq 0 }).Count -eq 0) 'Every room has descriptive and amenity data'
    Assert-That (@($rooms | Where-Object capacity -notin @(2,4,6)).Count -eq 0) 'Room capacities match the illustrated 2/4/6-bed types'
    foreach ($building in $buildings) {
        $buildingRooms = @($rooms | Where-Object buildingId -eq $building.buildingId)
        Assert-That ($buildingRooms.Count -eq 18) "$($building.buildingId) has exactly 18 rooms"
        if ($building.gender -in @('Nam','Nữ')) {
            Assert-That (@($buildingRooms | Where-Object gender -ne $building.gender).Count -eq 0) "$($building.BuildingId) rooms match its exclusive gender area"
        } else {
            Assert-That ($building.gender -eq 'Tất cả' -and @($buildingRooms | Where-Object gender -eq 'Nam').Count -eq 9 -and @($buildingRooms | Where-Object gender -eq 'Nữ').Count -eq 9) "$($building.BuildingId) separates nine rooms for each gender"
        }
        $floorGroups = @($buildingRooms | Group-Object floorNumber)
        Assert-That ($floorGroups.Count -eq 3 -and @($floorGroups | Where-Object Count -ne 6).Count -eq 0) "$($building.buildingId) has three floors with six rooms each"
    }
    Assert-That (($buildings | Where-Object buildingId -eq 'BLD-A').gender -eq 'Nam' -and ($buildings | Where-Object buildingId -eq 'BLD-B').gender -eq 'Nữ' -and ($buildings | Where-Object buildingId -eq 'BLD-C').gender -eq 'Tất cả') 'Buildings A and B are gender-exclusive while C allows both genders with room separation'

    Assert-That ($reservations.Count -eq 12) 'Initial residence data has 12 reservations'
    Assert-That (@($reservations | Where-Object status -ne 'CONFIRMED').Count -eq 0) 'Initial reservations are confirmed'
    Assert-That (@($reservations.reservationId | Select-Object -Unique).Count -eq 12) 'Reservation IDs are unique'
    Assert-That (@($reservations | Where-Object { $_.roomId -notin $rooms.roomId -or $_.studentId -notin $students.studentId }).Count -eq 0) 'Reservations reference seeded rooms and students'
    $reservationGendersMatch = $true
    foreach ($reservation in $reservations) {
        $student = $students | Where-Object studentId -eq $reservation.studentId
        $room = $rooms | Where-Object roomId -eq $reservation.roomId
        if ($student.gender -ne $room.gender) { $reservationGendersMatch = $false }
    }
    Assert-That $reservationGendersMatch 'Every seeded reservation uses a room area matching its student gender'
    Assert-That ($registrations.Count -eq 12) 'Initial residence data has 12 allocated registrations'
    Assert-That (@($registrations | Where-Object status -ne 'ALLOCATED').Count -eq 0) 'Initial registrations are allocated'
    Assert-That (@($registrations | Where-Object { $_.studentId -notin $students.studentId -or $_.roomId -notin $rooms.roomId }).Count -eq 0) 'Registrations reference seeded students and rooms'
    $registrationGendersMatch = $true
    foreach ($registration in $registrations) {
        $student = $students | Where-Object studentId -eq $registration.studentId
        $room = $rooms | Where-Object roomId -eq $registration.roomId
        if ($student.gender -ne $room.gender) { $registrationGendersMatch = $false }
    }
    Assert-That $registrationGendersMatch 'Every allocated sample registration uses a room area matching its student gender'
    $linksValid = $true
    foreach ($registration in $registrations) {
        $linked = @($reservations | Where-Object requestId -eq $registration.reservationRequestId)
        if ($linked.Count -ne 1 -or $linked[0].roomId -ne $registration.roomId -or $linked[0].studentId -ne $registration.studentId) { $linksValid = $false }
    }
    Assert-That $linksValid 'Every allocated registration links to its matching confirmed reservation'
    Assert-That ($history.Count -eq 48) 'Initial residence history has four rows per registration'
    $timelinesValid = $true
    foreach ($registration in $registrations) {
        $timeline = @($history | Where-Object registrationId -eq $registration.registrationId | Sort-Object changedAt)
        if (($timeline.newStatus -join ',') -ne 'PENDING,APPROVED,ROOM_HELD,ALLOCATED' -or @($timeline | Where-Object correlationId -ne $registration.correlationId).Count -ne 0) { $timelinesValid = $false }
    }
    Assert-That $timelinesValid 'Each residence history follows submit, review, hold and confirmation with one correlation ID'
    Assert-That (@($registrations | Where-Object studentId -in @('SV001','SV002')).Count -eq 0) 'Demo login students remain available for a new application'
    Assert-That ($idempotency.Count -eq 0 -and $journal.Count -eq 0) 'Transient deduplication and saga records start empty'
    foreach ($room in $rooms) {
        $occupied = @($reservations | Where-Object { $_.roomId -eq $room.roomId -and $_.status -eq 'CONFIRMED' }).Count
        Assert-That ($room.occupiedSlots -eq $occupied -and $room.reservedSlots -eq 0 -and $room.availableSlots -eq ($room.capacity-$occupied) -and $occupied -le $room.capacity) "Room $($room.roomCode) slot counters match confirmed reservations"
    }
    Assert-That (@($rooms | Where-Object occupiedSlots -gt 0).Count -eq 6) 'The 12 seeded residents are assigned to six gender-specific rooms'
    $commonStore = Get-Content (Join-Path $root 'services/Common/Common.cs') -Raw
    Assert-That ($commonStore.Contains('MySqlStore<T>') -and -not $commonStore.Contains('File.ReadAllText') -and -not $commonStore.Contains('File.WriteAllText')) 'Service persistence has no JSON-file runtime fallback'
    Assert-That ((Get-Content (Join-Path $root 'scripts/start.ps1') -Raw).Contains('MySQL là bắt buộc')) 'Default launcher refuses to start without MySQL configuration'
    Assert-That ((Get-Content (Join-Path $root 'services/StudentService/StudentService.csproj') -Raw).Contains('Seed.accounts.json')) 'Student and demo account catalogs are embedded in the service'
    Assert-That ((Get-Content (Join-Path $root 'services/DormitoryService/DormitoryService.csproj') -Raw).Contains('Seed.reservations.json')) 'Room occupancy seed is embedded in the service'
    Assert-That ((Get-Content (Join-Path $root 'services/RegistrationService/RegistrationService.csproj') -Raw).Contains('Seed.history.json')) 'Initial review history seed is embedded in the service'

    $completed = $true
    Write-Output "PASS: $($checks.Count) MySQL seed and catalog integrity checks."
}
catch { $failure = $_.Exception.Message; throw }
finally {
    New-Item -ItemType Directory -Force -Path (Split-Path $evidencePath -Parent) | Out-Null
    [pscustomobject]@{script='tests/backend/catalog-integrity.ps1';timestampUtc=[DateTime]::UtcNow.ToString('o');storage='static MySQL seed/catalog validation';runCompleted=$completed;passed=@($checks | Where-Object passed).Count;total=$checks.Count;failure=$failure;tests=@($checks)} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $evidencePath -Encoding utf8
    Write-Output "Sanitized test report: $evidencePath"
}
