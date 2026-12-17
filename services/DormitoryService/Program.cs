using Dormitory.Common;
using DormitoryService;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("DORM_URL") ?? "http://localhost:5002");
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
var app = builder.Build();
app.UseCors();

var roomStore = new MySqlStore<Room>("dormitory", "rooms.json");
var reservationStore = new MySqlStore<Reservation>("dormitory", "reservations.json");
var buildingStore = new MySqlStore<Building>("dormitory", "buildings.json");
var gate = new object();
var rooms = roomStore.Load();
var reservations = reservationStore.Load();
var buildings = buildingStore.Load();
var seededBuildings = SeedCatalog.Read<Building>(typeof(Room).Assembly, "DormitoryService.Seed.buildings.json");
if(reservations.Count==0)
{
    reservations=SeedCatalog.Read<Reservation>(typeof(Room).Assembly,"DormitoryService.Seed.reservations.json");
    reservationStore.Save(reservations);
}
else
{
    var seededReservations = SeedCatalog.Read<Reservation>(typeof(Room).Assembly, "DormitoryService.Seed.reservations.json");
    var legacySharedRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ROOM-A206", "ROOM-B204", "ROOM-C202" };
    var movedReservations = false;
    for (var index = 0; index < reservations.Count; index++)
    {
        var current = reservations[index];
        var seed = seededReservations.FirstOrDefault(item => item.ReservationId == current.ReservationId
            && item.RequestId == current.RequestId && item.StudentId == current.StudentId);
        if (seed is null || !legacySharedRooms.Contains(current.RoomId) || current.RoomId == seed.RoomId) continue;
        reservations[index] = current with { RoomId = seed.RoomId };
        movedReservations = true;
    }
    if (movedReservations) reservationStore.Save(reservations);
}

// Upgrade the earlier three-room demonstration without resetting reservations,
// prices, statuses, custom records or room identifiers already in use.
var catalogChanged = false;
foreach (var seed in SeedCatalog.Read<Room>(typeof(Room).Assembly, "DormitoryService.Seed.rooms.json"))
{
    var index = rooms.FindIndex(room => room.RoomId.Equals(seed.RoomId, StringComparison.OrdinalIgnoreCase)
        || room.RoomCode.Equals(seed.RoomCode, StringComparison.OrdinalIgnoreCase));
    if (index < 0) { rooms.Add(seed); catalogChanged = true; continue; }
    var old = rooms[index];
    // Replace only the exact descriptions shipped by the former generated
    // catalog. User-authored text remains untouched during catalog upgrades.
    var previousSeedDescription = old.Description is { } description
        && description.StartsWith($"Phòng {old.RoomCode} có {old.Capacity} chỗ ngủ bố trí theo kiểu ", StringComparison.Ordinal)
        && description.EndsWith(". Ảnh là hình minh họa của bộ dữ liệu mẫu.", StringComparison.Ordinal);
    var previousCatalogDescription = old.Description is { } catalogDescription
        && catalogDescription.StartsWith($"Phòng {old.RoomCode} có cửa sổ hướng ", StringComparison.Ordinal)
        && catalogDescription.EndsWith(", khu học tập và giường tầng gọn gàng.", StringComparison.Ordinal);
    var obsoleteGeneratedDescription = (previousSeedDescription || previousCatalogDescription || new[] { "vườn cây", "sân nội khu", "khu học tập", "lối dạo bộ", "sân trường", "khu thể thao" }
        .Any(view => old.Description == $"Phòng {old.RoomCode} có cửa sổ hướng {view}, khu học tập và giường tầng gọn gàng.")
        ) && !string.IsNullOrWhiteSpace(seed.Description) && old.Description != seed.Description;
    var buildingGender = seededBuildings.FirstOrDefault(building => building.BuildingId.Equals(seed.BuildingId, StringComparison.OrdinalIgnoreCase))?.Gender;
    var roomGender = buildingGender is "Nam" or "Nữ" ? buildingGender : string.IsNullOrWhiteSpace(old.Gender) ? seed.Gender : old.Gender;
    if (string.IsNullOrWhiteSpace(old.ImageUrl) || string.IsNullOrWhiteSpace(old.Description)
        || obsoleteGeneratedDescription || old.AreaSqm is null || old.Amenities is not { Length: > 0 }
        || old.Gender != roomGender)
    {
        rooms[index] = old with
        {
            ImageUrl = string.IsNullOrWhiteSpace(old.ImageUrl) ? seed.ImageUrl : old.ImageUrl,
            Description = string.IsNullOrWhiteSpace(old.Description) || obsoleteGeneratedDescription ? seed.Description : old.Description,
            AreaSqm = old.AreaSqm ?? seed.AreaSqm,
            Amenities = old.Amenities is { Length: > 0 } ? old.Amenities : seed.Amenities,
            Gender = roomGender
        };
        catalogChanged = true;
    }
}
if (catalogChanged) roomStore.Save(rooms);
catalogChanged = false;
foreach (var seed in seededBuildings)
{
    var index = buildings.FindIndex(building => building.BuildingId.Equals(seed.BuildingId, StringComparison.OrdinalIgnoreCase));
    if (index < 0) { buildings.Add(seed); catalogChanged = true; continue; }
    var old = buildings[index];
    if (string.IsNullOrWhiteSpace(old.ImageUrl) || string.IsNullOrWhiteSpace(old.Description) || old.FloorCount is null
        || string.IsNullOrWhiteSpace(old.Gender) || !old.Gender.Equals(seed.Gender, StringComparison.Ordinal))
    {
        buildings[index] = old with
        {
            ImageUrl = string.IsNullOrWhiteSpace(old.ImageUrl) ? seed.ImageUrl : old.ImageUrl,
            Description = string.IsNullOrWhiteSpace(old.Description) ? seed.Description : old.Description,
            FloorCount = old.FloorCount ?? seed.FloorCount,
            Gender = string.IsNullOrWhiteSpace(seed.Gender) ? old.Gender : seed.Gender
        };
        catalogChanged = true;
    }
}
if (catalogChanged) buildingStore.Save(buildings);

// Reservations are the source of truth; room counters are rebuilt from them on startup.
PersistDerivedRooms();

bool Staff(HttpContext context) => Auth.IsRole(context, "ADMIN");
bool CanReadReservation(HttpContext context, string studentId) =>
    Auth.TryGet(context, out var user) && (Staff(context) || user.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase));

app.MapGet("/health", () => new { service = "Dormitory Service", status = "UP", port = 5002 });
app.MapGet("/api/buildings", () => { lock (gate) return Results.Ok(buildings.ToArray()); });
app.MapGet("/api/reservations", (HttpContext context) =>
{
    if (!Staff(context)) return Auth.TryGet(context, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    lock (gate)
    {
        ExpireHolds();
        return Results.Ok(reservations.OrderByDescending(item => item.CreatedAt).ToArray());
    }
});
app.MapPost("/api/buildings", (Building building, HttpContext context) =>
{
    if (!Staff(context)) return Auth.TryGet(context, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    lock (gate)
    {
        if (string.IsNullOrWhiteSpace(building.BuildingId) || string.IsNullOrWhiteSpace(building.BuildingName))
            return ApiResults.Error(400, "VALIDATION_ERROR", "Mã tòa và tên tòa là bắt buộc");
        if (!IsBuildingGender(building.Gender))
            return ApiResults.Error(400, "INVALID_BUILDING_GENDER", "Khu giới tính của tòa phải là Nam, Nữ hoặc Tất cả");
        if (buildings.Any(x => x.BuildingId.Equals(building.BuildingId, StringComparison.OrdinalIgnoreCase)))
            return ApiResults.Error(409, "BUILDING_EXISTS", "Mã tòa đã tồn tại");
        buildings.Add(building);
        try { buildingStore.Save(buildings); }
        catch { buildings.Remove(building); throw; }
        return Results.Created($"/api/buildings/{building.BuildingId}", building);
    }
});

app.MapGet("/api/rooms", () => { lock (gate) return Results.Ok(rooms.ToArray()); });
app.MapGet("/api/rooms/available", () => { lock (gate) return Results.Ok(rooms.Where(room => room.Status == "ACTIVE" && room.AvailableSlots > 0).ToArray()); });
app.MapGet("/api/rooms/{id}", (string id) =>
{
    lock (gate)
    {
        var room = FindRoom(id);
        return room is null ? ApiResults.Error(404, "ROOM_NOT_FOUND", "Không tìm thấy phòng") : Results.Ok(room);
    }
});
app.MapPost("/api/rooms", (RoomWrite request, HttpContext context) =>
{
    if (!Staff(context)) return Auth.TryGet(context, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    lock (gate)
    {
        if (!ValidRoomWrite(request)) return ApiResults.Error(400, "VALIDATION_ERROR", "Thông tin phòng không hợp lệ");
        if (rooms.Any(room => room.RoomCode.Equals(request.RoomCode, StringComparison.OrdinalIgnoreCase)))
            return ApiResults.Error(409, "DUPLICATE_ROOM", "Mã phòng đã tồn tại");
        var building = FindBuilding(request);
        if (building is null) return ApiResults.Error(400, "BUILDING_NOT_FOUND", "Không tìm thấy tòa nhà");
        var genderError = ResolveRoomGender(building, request.Gender, out var roomGender);
        if (genderError is not null) return genderError;
        var room = new Room("ROOM-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), request.RoomCode,
            building.BuildingId, building.BuildingName, request.FloorNumber, request.RoomType, request.Capacity, 0, 0,
            request.Price, request.Status ?? "ACTIVE", DateTime.UtcNow, DateTime.UtcNow,
            request.ImageUrl, request.Description, request.AreaSqm, request.Amenities, roomGender);
        rooms.Add(room);
        try { roomStore.Save(rooms); }
        catch { rooms.Remove(room); throw; }
        return Results.Created($"/api/rooms/{room.RoomId}", room);
    }
});
app.MapPut("/api/rooms/{id}", (string id, RoomWrite request, HttpContext context) =>
{
    if (!Staff(context)) return Auth.TryGet(context, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    lock (gate)
    {
        var index = rooms.FindIndex(room => room.RoomId.Equals(id, StringComparison.OrdinalIgnoreCase) || room.RoomCode.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return ApiResults.Error(404, "ROOM_NOT_FOUND", "Không tìm thấy phòng");
        var old = rooms[index];
        if (!ValidRoomWrite(request)) return ApiResults.Error(400, "VALIDATION_ERROR", "Thông tin phòng không hợp lệ");
        if (request.Capacity < old.ReservedSlots + old.OccupiedSlots)
            return ApiResults.Error(409, "CAPACITY_BELOW_USAGE", "Sức chứa không thể nhỏ hơn số chỗ đã giữ/đang sử dụng");
        if (rooms.Where((_, i) => i != index).Any(room => room.RoomCode.Equals(request.RoomCode, StringComparison.OrdinalIgnoreCase)))
            return ApiResults.Error(409, "DUPLICATE_ROOM", "Mã phòng đã tồn tại");
        var building = FindBuilding(request);
        if (building is null) return ApiResults.Error(400, "BUILDING_NOT_FOUND", "Không tìm thấy tòa nhà");
        var genderError = ResolveRoomGender(building, request.Gender, out var roomGender);
        if (genderError is not null) return genderError;
        if (!string.Equals(old.Gender, roomGender, StringComparison.OrdinalIgnoreCase)
            && old.ReservedSlots + old.OccupiedSlots > 0)
            return ApiResults.Error(409, "GENDER_CHANGE_WITH_OCCUPANTS", "Không thể đổi khu giới tính khi phòng đang có người ở hoặc được giữ");
        rooms[index] = old with { RoomCode = request.RoomCode, BuildingId = building.BuildingId, BuildingName = building.BuildingName,
            FloorNumber = request.FloorNumber, RoomType = request.RoomType, Capacity = request.Capacity,
            Price = request.Price, Status = request.Status ?? old.Status, UpdatedAt = DateTime.UtcNow,
            ImageUrl = request.ImageUrl ?? old.ImageUrl, Description = request.Description ?? old.Description,
            AreaSqm = request.AreaSqm ?? old.AreaSqm, Amenities = request.Amenities ?? old.Amenities, Gender = roomGender };
        try { roomStore.Save(rooms); }
        catch { rooms[index] = old; throw; }
        return Results.Ok(rooms[index]);
    }
});

// These endpoints are private to Registration Service. A user's bearer token is never enough
// to bypass the registration approval and room selection steps.
app.MapPost("/api/rooms/{id}/reserve", async (string id, HoldRequest request, HttpContext context) =>
{
    var result = Reserve(id, request, context);
    // Opt-in failure demonstration: commit the hold, then delay only its response.
    if (Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true" && ServiceAuth.IsInternal(context)
        && result is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 200 or 201 }
        && int.TryParse(context.Request.Headers["X-Test-Reserve-Delay-Ms"], out var delay))
        await Task.Delay(Math.Clamp(delay, 0, 10000));
    return result;
});

IResult Reserve(string id, HoldRequest request, HttpContext context)
{
    if (!ServiceAuth.IsInternal(context)) return ApiResults.Unauthorized();
    if (string.IsNullOrWhiteSpace(request.RequestId) || string.IsNullOrWhiteSpace(request.StudentId))
        return ApiResults.Error(400, "VALIDATION_ERROR", "StudentId và RequestId là bắt buộc");
    if (request.Gender is not ("Nam" or "Nữ"))
        return ApiResults.Error(409, "STUDENT_GENDER_REQUIRED", "Cần xác minh giới tính Nam hoặc Nữ trước khi giữ phòng");
    lock (gate)
    {
        ExpireHolds();
        var prior = reservations.FirstOrDefault(item => item.RequestId.Equals(request.RequestId, StringComparison.OrdinalIgnoreCase));
        if (prior is not null)
        {
            if (prior.RoomId.Equals(id, StringComparison.OrdinalIgnoreCase) && prior.StudentId.Equals(request.StudentId, StringComparison.OrdinalIgnoreCase) && prior.Status is "HELD" or "CONFIRMED")
            {
                var priorRoom = FindRoom(id);
                if (priorRoom is null) return ApiResults.Error(404, "ROOM_NOT_FOUND", "Không tìm thấy phòng");
                if (!string.Equals(priorRoom.Gender, request.Gender, StringComparison.OrdinalIgnoreCase))
                    return ApiResults.Error(409, "GENDER_MISMATCH", "Khu vực phòng không phù hợp với giới tính sinh viên");
                return Results.Ok(prior);
            }
            return ApiResults.Error(409, "REQUEST_ID_CONFLICT", "RequestId đã được dùng với nội dung khác");
        }
        var room = FindRoom(id);
        if (room is null) return ApiResults.Error(404, "ROOM_NOT_FOUND", "Không tìm thấy phòng");
        if (room.Status != "ACTIVE") return ApiResults.Error(409, "ROOM_INACTIVE", "Phòng không nhận đăng ký");
        if (!string.Equals(room.Gender, request.Gender, StringComparison.OrdinalIgnoreCase))
            return ApiResults.Error(409, "GENDER_MISMATCH", "Khu vực phòng không phù hợp với giới tính sinh viên");
        if (room.AvailableSlots < 1) return ApiResults.Error(409, "ROOM_FULL", "Phòng đã hết chỗ");
        var expiresAt = request.ExpiresAt ?? DateTime.UtcNow.AddHours(24);
        if (expiresAt <= DateTime.UtcNow || expiresAt > DateTime.UtcNow.AddDays(2))
            return ApiResults.Error(400, "INVALID_EXPIRY", "Thời hạn giữ chỗ không hợp lệ");
        var reservation = new Reservation("RSV-" + Guid.NewGuid().ToString("N")[..12], request.RequestId, room.RoomId,
            request.StudentId, "HELD", DateTime.UtcNow, expiresAt, null, context.Request.Headers["X-Correlation-ID"].FirstOrDefault());
        reservations.Add(reservation);
        try { reservationStore.Save(reservations); }
        catch { reservations.Remove(reservation); throw; }
        PersistDerivedRooms();
        return Results.Created($"/api/reservations/{reservation.RequestId}", reservation);
    }
}

app.MapPost("/api/rooms/{id}/confirm", (string id, HoldRequest request, HttpContext context) =>
{
    if (!ServiceAuth.IsInternal(context)) return ApiResults.Unauthorized();
    lock (gate)
    {
        ExpireHolds();
        var index = reservations.FindIndex(item => item.RequestId.Equals(request.RequestId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return ApiResults.Error(404, "RESERVATION_NOT_FOUND", "Không tìm thấy lượt giữ chỗ");
        var reservation = reservations[index];
        if (!reservation.RoomId.Equals(id, StringComparison.OrdinalIgnoreCase)) return ApiResults.Error(409, "ROOM_MISMATCH", "Phòng không khớp");
        if (!reservation.StudentId.Equals(request.StudentId, StringComparison.OrdinalIgnoreCase)) return ApiResults.Error(403, "STUDENT_MISMATCH", "Sinh viên không khớp lượt giữ chỗ");
        if (reservation.Status == "CONFIRMED") return Results.Ok(reservation);
        if (reservation.Status != "HELD") return ApiResults.Error(409, "RESERVATION_NOT_HELD", "Giữ chỗ không còn hiệu lực");
        reservations[index] = reservation with { Status = "CONFIRMED" };
        try { reservationStore.Save(reservations); }
        catch { reservations[index] = reservation; throw; }
        PersistDerivedRooms();
        return Results.Ok(reservations[index]);
    }
});

app.MapPost("/api/rooms/{id}/release", (string id, HoldRequest request, HttpContext context) =>
{
    if (!ServiceAuth.IsInternal(context)) return ApiResults.Unauthorized();
    lock (gate) return Release(id, request.RequestId, request.StudentId, "RELEASED");
});

app.MapGet("/api/reservations/{requestId}", (string requestId, HttpContext context) =>
{
    if (!ServiceAuth.IsInternal(context) && !Auth.TryGet(context, out _)) return ApiResults.Unauthorized();
    lock (gate)
    {
        ExpireHolds();
        var reservation = reservations.FirstOrDefault(item => item.RequestId.Equals(requestId, StringComparison.OrdinalIgnoreCase));
        if (reservation is null) return ApiResults.Error(404, "RESERVATION_NOT_FOUND", "Không tìm thấy lượt giữ chỗ");
        if (!ServiceAuth.IsInternal(context) && !CanReadReservation(context, reservation.StudentId)) return ApiResults.Forbidden();
        return Results.Ok(reservation);
    }
});

using var expiryTimer = new Timer(_ =>
{
    try { lock (gate) ExpireHolds(); }
    catch (Exception error) { app.Logger.LogError(error, "Failed to expire dormitory holds"); }
}, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
app.Run();

Room? FindRoom(string id) => rooms.FirstOrDefault(room => room.RoomId.Equals(id, StringComparison.OrdinalIgnoreCase) || room.RoomCode.Equals(id, StringComparison.OrdinalIgnoreCase));

bool ValidRoomWrite(RoomWrite request) => !string.IsNullOrWhiteSpace(request.RoomCode) && !string.IsNullOrWhiteSpace(request.RoomType)
    && (!string.IsNullOrWhiteSpace(request.BuildingId) || !string.IsNullOrWhiteSpace(request.BuildingName))
    && (request.Gender is null or "Nam" or "Nữ")
    && request.FloorNumber >= 0 && request.Capacity > 0 && request.Price >= 0
    && (request.AreaSqm is null || request.AreaSqm > 0)
    && (request.ImageUrl is null || request.ImageUrl.StartsWith("/assets/", StringComparison.Ordinal)
        || Uri.TryCreate(request.ImageUrl, UriKind.Absolute, out var imageUri) && imageUri.Scheme is "https" or "http")
    && request.Status is null or "ACTIVE" or "INACTIVE" or "MAINTENANCE";

Building? FindBuilding(RoomWrite request) => buildings.FirstOrDefault(item =>
    (!string.IsNullOrWhiteSpace(request.BuildingId) && item.BuildingId.Equals(request.BuildingId, StringComparison.OrdinalIgnoreCase))
    || (!string.IsNullOrWhiteSpace(request.BuildingName) && item.BuildingName.Equals(request.BuildingName, StringComparison.OrdinalIgnoreCase)));

bool IsBuildingGender(string? gender) => gender is "Nam" or "Nữ" or "Tất cả";

IResult? ResolveRoomGender(Building building, string? requestedGender, out string roomGender)
{
    roomGender = "";
    if (building.Gender is "Nam" or "Nữ")
    {
        if (requestedGender is not null && !requestedGender.Equals(building.Gender, StringComparison.OrdinalIgnoreCase))
            return ApiResults.Error(409, "BUILDING_GENDER_MISMATCH", "Giới tính của phòng phải khớp với khu giới tính của tòa nhà");
        roomGender = building.Gender;
        return null;
    }
    if (building.Gender == "Tất cả" && (requestedGender is "Nam" or "Nữ"))
    {
        roomGender = requestedGender;
        return null;
    }
    return ApiResults.Error(400, "ROOM_GENDER_REQUIRED", "Phòng trong tòa dùng chung cần được phân khu Nam hoặc Nữ");
}

void PersistDerivedRooms()
{
    for (var i = 0; i < rooms.Count; i++)
    {
        var room = rooms[i];
        rooms[i] = room with
        {
            ReservedSlots = reservations.Count(item => item.RoomId == room.RoomId && item.Status == "HELD" && item.ExpiresAt.HasValue && item.ExpiresAt.Value > DateTime.UtcNow),
            OccupiedSlots = reservations.Count(item => item.RoomId == room.RoomId && item.Status == "CONFIRMED"),
            UpdatedAt = DateTime.UtcNow
        };
    }
    try { roomStore.Save(rooms); }
    catch (Exception error)
    {
        // Reservation writes have committed; counters can be reconstructed on restart.
        app.Logger.LogError(error, "Unable to persist room counters derived from reservations");
    }
}

void ExpireHolds()
{
    var changed = new List<(int Index, Reservation Previous)>();
    for (var i = 0; i < reservations.Count; i++)
    {
        var reservation = reservations[i];
        if (reservation.Status != "HELD" || reservation.ExpiresAt is null || reservation.ExpiresAt.Value > DateTime.UtcNow) continue;
        reservations[i] = reservation with { Status = "RELEASED", ReleaseReason = "EXPIRED" };
        changed.Add((i, reservation));
    }
    if (changed.Count == 0) return;
    try { reservationStore.Save(reservations); }
    catch (Exception error)
    {
        // Restore in-memory state so a later timer tick can retry the durable expiry.
        foreach (var (index, previous) in changed) reservations[index] = previous;
        app.Logger.LogError(error, "Unable to persist expired reservation state");
        return;
    }
    PersistDerivedRooms();
}

IResult Release(string roomId, string requestId, string studentId, string finalStatus)
{
    var index = reservations.FindIndex(item => item.RequestId.Equals(requestId, StringComparison.OrdinalIgnoreCase));
    if (index < 0) return ApiResults.Error(404, "RESERVATION_NOT_FOUND", "Không tìm thấy lượt giữ chỗ");
    var reservation = reservations[index];
    if (!reservation.RoomId.Equals(roomId, StringComparison.OrdinalIgnoreCase)) return ApiResults.Error(409, "ROOM_MISMATCH", "Phòng không khớp");
    if (!reservation.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase)) return ApiResults.Error(403, "STUDENT_MISMATCH", "Sinh viên không khớp lượt giữ chỗ");
    if (reservation.Status == "RELEASED") return Results.Ok(reservation);
    if (reservation.Status == "CONFIRMED") return ApiResults.Error(409, "RESERVATION_CONFIRMED", "Không giải phóng chỗ đã xác nhận");
    reservations[index] = reservation with { Status = "RELEASED", ReleaseReason = finalStatus };
    try { reservationStore.Save(reservations); }
    catch { reservations[index] = reservation; throw; }
    PersistDerivedRooms();
    return Results.Ok(reservations[index]);
}
