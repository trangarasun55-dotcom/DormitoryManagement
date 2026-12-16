using Dormitory.Common;
using RegistrationService;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("REGISTRATION_URL") ?? "http://localhost:5003");
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHttpClient("downstream", c => c.Timeout = TimeSpan.FromSeconds(5));
var app = builder.Build();
app.UseCors();

// All changes are serialized within this instance, including downstream saga steps.
var writeGate = new SemaphoreSlim(1, 1);
app.Use(async (context, next) =>
{
    if ((context.Request.Path.StartsWithSegments("/api/registrations") || context.Request.Path.StartsWithSegments("/api/process-logs"))
        && context.Request.Method != "OPTIONS")
    {
        await writeGate.WaitAsync(context.RequestAborted);
        try { await next(); }
        finally { writeGate.Release(); }
    }
    else await next();
});

var regStore = new MySqlStore<Registration>("registration", "registrations.json");
var histStore = new MySqlStore<RegHistory>("registration", "history.json");
var idemStore = new MySqlStore<Idempotency>("registration", "idempotency.json");
var sagaStore = new MySqlStore<SagaJournal>("registration", "journal.json");
var regs = regStore.Load();
var histories = histStore.Load();
var idems = idemStore.Load();
var sagas = sagaStore.Load();
if(regs.Count==0 && histories.Count==0 && idems.Count==0 && sagas.Count==0)
{
    regs=SeedCatalog.Read<Registration>(typeof(Registration).Assembly,"RegistrationService.Seed.registrations.json");
    histories=SeedCatalog.Read<RegHistory>(typeof(Registration).Assembly,"RegistrationService.Seed.history.json");
    regStore.Save(regs);
    histStore.Save(histories);
}
else
{
    var seededRegistrations = SeedCatalog.Read<Registration>(typeof(Registration).Assembly, "RegistrationService.Seed.registrations.json");
    var legacySharedRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ROOM-A206", "ROOM-B204", "ROOM-C202" };
    var movedRegistrations = false;
    for (var index = 0; index < regs.Count; index++)
    {
        var current = regs[index];
        var seed = seededRegistrations.FirstOrDefault(item => item.RegistrationId == current.RegistrationId
            && item.StudentId == current.StudentId && item.ReservationRequestId == current.ReservationRequestId);
        if (current.Status != "ALLOCATED" || current.RoomId is null || !legacySharedRooms.Contains(current.RoomId)
            || seed?.RoomId is null || current.RoomId == seed.RoomId) continue;
        regs[index] = current with { RoomId = seed.RoomId };
        movedRegistrations = true;
    }
    if (movedRegistrations) regStore.Save(regs);
}
var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("downstream");

string Base(string key) => Environment.GetEnvironmentVariable(key) ?? (key == "STUDENT_URL" ? "http://localhost:5001" : "http://localhost:5002");
string ServiceSecret() => Environment.GetEnvironmentVariable("DORM_SERVICE_SECRET") ?? "dormitory-service-dev-secret-change-me";
int HoldTtlSeconds() => int.TryParse(Environment.GetEnvironmentVariable("HOLD_TTL_SECONDS"), out var configured) ? Math.Clamp(configured, 1, 86400) : 86400;
string? Bearer(HttpContext c) => c.Request.Headers.Authorization.FirstOrDefault();
string Correlation(HttpContext c) => c.Request.Headers["X-Correlation-ID"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
bool Staff(HttpContext c) => Auth.IsRole(c, "ADMIN");
bool CanAccess(HttpContext c, string studentId) => Auth.TryGet(c, out var u) && (Staff(c) || u.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase));
int Find(string id) => regs.FindIndex(x => x.RegistrationId.Equals(id, StringComparison.OrdinalIgnoreCase) || x.RequestId.Equals(id, StringComparison.OrdinalIgnoreCase));

ApplicationDetails NormalizeDetails(ApplicationDetails details) => details with
{
    Email = details.Email?.Trim(), Phone = Regex.Replace(details.Phone ?? "", @"[\s.]", ""),
    Address = details.Address?.Trim(), EmergencyContactName = details.EmergencyContactName?.Trim(),
    EmergencyContactPhone = Regex.Replace(details.EmergencyContactPhone ?? "", @"[\s.]", ""),
    EmergencyRelationship = details.EmergencyRelationship?.Trim(), Semester = details.Semester?.Trim(),
    Reason = details.Reason?.Trim(), SpecialNeeds = details.SpecialNeeds?.Trim()
};

string? ValidateDetails(ApplicationDetails details)
{
    if (string.IsNullOrWhiteSpace(details.Email) || details.Email.Length > 254
        || !Regex.IsMatch(details.Email, @"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$")) return "Email không hợp lệ";
    if (!Regex.IsMatch(details.Phone ?? "", @"^0[0-9]{9}$")) return "Số điện thoại phải có 10 chữ số và bắt đầu bằng 0";
    if (string.IsNullOrWhiteSpace(details.Address) || details.Address.Length > 500) return "Địa chỉ thường trú là bắt buộc, tối đa 500 ký tự";
    if (string.IsNullOrWhiteSpace(details.EmergencyContactName) || details.EmergencyContactName.Length > 120) return "Họ tên người liên hệ là bắt buộc, tối đa 120 ký tự";
    if (!Regex.IsMatch(details.EmergencyContactPhone ?? "", @"^0[0-9]{9}$")) return "Số điện thoại người liên hệ phải có 10 chữ số và bắt đầu bằng 0";
    if (string.IsNullOrWhiteSpace(details.EmergencyRelationship) || details.EmergencyRelationship.Length > 80) return "Quan hệ người liên hệ là bắt buộc, tối đa 80 ký tự";
    if (string.IsNullOrWhiteSpace(details.Semester) || details.Semester.Length > 120) return "Học kỳ là bắt buộc, tối đa 120 ký tự";
    if (string.IsNullOrWhiteSpace(details.Reason) || details.Reason.Length < 20 || details.Reason.Length > 500) return "Lý do đăng ký cần từ 20 đến 500 ký tự";
    if (details.SpecialNeeds?.Length > 300) return "Ghi chú nhu cầu đặc biệt không quá 300 ký tự";
    return details.DeclarationAccepted ? null : "Cần xác nhận cam đoan trước khi gửi hồ sơ";
}

async Task<(bool Ok, JsonElement Body, int Status, string? Error)> SendJson(HttpMethod method, string url, object? body, HttpContext? caller, bool internalCall = false)
{
    try
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (internalCall) request.Headers.TryAddWithoutValidation("X-Service-Key", ServiceSecret());
        else if (caller is not null && Bearer(caller) is { } bearer) request.Headers.TryAddWithoutValidation("Authorization", bearer);
        var correlationId = caller is null ? null : caller.Request.Headers["X-Correlation-ID"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(correlationId)) request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlationId);
        if (internalCall && caller is not null && Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true"
            && caller.Request.Headers.TryGetValue("X-Test-Reserve-Delay-Ms", out var delay))
            request.Headers.TryAddWithoutValidation("X-Test-Reserve-Delay-Ms", delay.ToString());
        using var response = await http.SendAsync(request);
        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
        return (response.IsSuccessStatusCode, document.RootElement.Clone(), (int)response.StatusCode, response.IsSuccessStatusCode ? null : raw);
    }
    catch (Exception ex) { return (false, default, 504, ex.Message); }
}

async Task<(bool Ok, JsonElement Body, int Status, string? Error)> GetJson(string url, HttpContext? caller, bool internalCall = false) =>
    await SendJson(HttpMethod.Get, url, null, caller, internalCall);

void SaveSaga(SagaJournal saga)
{
    var i = sagas.FindIndex(x => x.OperationId == saga.OperationId);
    var previous = i < 0 ? null : sagas[i];
    if (i < 0) sagas.Add(saga); else sagas[i] = saga;
    try { sagaStore.Save(sagas); }
    catch
    {
        if (i < 0) sagas.Remove(saga); else sagas[i] = previous!;
        throw;
    }
}

void SaveIdempotency(string key, string hash, string operation, Registration response)
{
    var existing = idems.FirstOrDefault(item => item.Key == key);
    if (existing is not null)
    {
        if (existing.RequestHash != hash || existing.Operation != operation)
            throw new InvalidOperationException("Idempotency key is already bound to a different request");
        return;
    }
    idems.Add(new Idempotency(key, hash, response.RegistrationId, JsonSerializer.Serialize(response, JsonOpts.Options), DateTime.UtcNow, operation));
    try { idemStore.Save(idems); }
    catch { idems.RemoveAll(item => item.Key == key); throw; }
}

void AddHistory(string registrationId, string? oldStatus, string newStatus, string actor, string reason, string? correlationId)
{
    histories.Add(new RegHistory("H-" + Guid.NewGuid().ToString("N")[..12], registrationId, oldStatus, newStatus, actor, DateTime.UtcNow, reason, correlationId));
    histStore.Save(histories);
}

void SaveTransition(Registration next, string? oldStatus, string actor, string reason)
{
    var i = Find(next.RegistrationId);
    if (i < 0) throw new InvalidOperationException("Registration disappeared during update");
    var old = regs[i];
    var historyCount = histories.Count;
    regs[i] = next with { UpdatedAt = DateTime.UtcNow };
    try
    {
        regStore.Save(regs);
        AddHistory(next.RegistrationId, oldStatus ?? old.Status, next.Status, actor, reason, next.CorrelationId);
    }
    catch
    {
        regs[i] = old;
        if (histories.Count > historyCount) histories.RemoveRange(historyCount, histories.Count - historyCount);
        try { regStore.Save(regs); } catch (Exception rollbackError) { app.Logger.LogError(rollbackError, "Registration rollback failed for {RegistrationId}", next.RegistrationId); }
        throw;
    }
}

IResult IdempotentReplay(string key, string hash, string operation, int statusCode)
{
    var old = idems.FirstOrDefault(x => x.Key == key);
    if (old is null) return ApiResults.Error(409, "IDEMPOTENCY_NOT_FOUND", "Không tìm thấy khóa yêu cầu");
    if (old.RequestHash != hash || old.Operation != operation) return ApiResults.Error(409, "IDEMPOTENCY_CONFLICT", "Idempotency-Key đã dùng cho nội dung khác");
    return Results.Content(old.ResponseJson, "application/json", Encoding.UTF8, statusCode);
}

app.MapGet("/health", () => new { service = "Registration Service", status = "UP", port = 5003 });
app.MapGet("/api/registrations", (HttpContext c) =>
{
    if (!Auth.TryGet(c, out var u)) return ApiResults.Unauthorized();
    return Staff(c) ? Results.Ok(regs) : Results.Ok(regs.Where(x => x.StudentId.Equals(u.StudentId, StringComparison.OrdinalIgnoreCase)));
});
app.MapGet("/api/process-logs", (HttpContext c) =>
{
    if (!Staff(c)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    return Results.Ok(sagas.OrderByDescending(item => item.UpdatedAt).ToArray());
});

app.MapPost("/api/registrations", async (CreateRegistration req, HttpContext c) =>
{
    if (!Auth.TryGet(c, out var user)) return ApiResults.Unauthorized();
    if (!CanAccess(c, req.StudentId)) return ApiResults.Forbidden();
    if (string.IsNullOrWhiteSpace(req.StudentId) || req.StartDate == default || req.EndDate == default || req.EndDate.Date <= req.StartDate.Date)
        return ApiResults.Error(400, "INVALID_DATE_RANGE", "Ngày kết thúc phải sau ngày bắt đầu");
    if (req.Note?.Length > 1000) return ApiResults.Error(400, "VALIDATION_ERROR", "Ghi chú không được vượt quá 1000 ký tự");
    var details = req.ApplicationDetails is null ? null : NormalizeDetails(req.ApplicationDetails);
    if (details is not null && ValidateDetails(details) is { } detailsError)
        return ApiResults.Error(400, "INVALID_APPLICATION_DETAILS", detailsError);
    var rawKey = c.Request.Headers["Idempotency-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(rawKey)) return ApiResults.Error(400, "IDEMPOTENCY_KEY_REQUIRED", "Thiếu Idempotency-Key");
    var key = "create:" + rawKey.Trim();
    if (key.Length > 100) return ApiResults.Error(400, "IDEMPOTENCY_KEY_TOO_LONG", "Idempotency-Key quá dài");
    // Preserve hashes issued before ApplicationDetails existed for legacy clients.
    var requestJson = req.ApplicationDetails is null
        ? JsonSerializer.Serialize(new { req.StudentId, req.StartDate, req.EndDate, req.Note })
        : JsonSerializer.Serialize(req);
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestJson)));
    var prior = idems.FirstOrDefault(x => x.Key == key);
    if (prior is not null) return IdempotentReplay(key, hash, "create", 201);
    if (regs.Any(x => x.StudentId.Equals(req.StudentId, StringComparison.OrdinalIgnoreCase) && x.Status is "PENDING" or "APPROVED" or "ROOM_HELD" or "ALLOCATED"))
        return ApiResults.Error(409, "ACTIVE_REGISTRATION_EXISTS", "Sinh viên đã có đơn đang hiệu lực");

    var eligibility = await GetJson($"{Base("STUDENT_URL")}/api/students/{Uri.EscapeDataString(req.StudentId)}/eligibility", c);
    if (!eligibility.Ok) return ApiResults.Error(eligibility.Status == 404 ? 404 : 502, "STUDENT_SERVICE_ERROR", "Không thể xác minh sinh viên", Correlation(c));
    if (!eligibility.Body.TryGetProperty("eligible", out var eligible) || eligible.ValueKind != JsonValueKind.True)
        return ApiResults.Error(409, "STUDENT_NOT_ELIGIBLE", "Sinh viên không đủ điều kiện");

    var now = DateTime.UtcNow;
    var corr = Correlation(c);
    var registration = new Registration("REG-" + Guid.NewGuid().ToString("N")[..12], "REQ-" + Guid.NewGuid().ToString("N")[..16], req.StudentId, null, now, req.StartDate, req.EndDate, "PENDING", req.Note, null, corr, now, now, null, details);
    var response = JsonSerializer.Serialize(registration, JsonOpts.Options);
    var historyCount = histories.Count;
    try
    {
        regs.Add(registration);
        regStore.Save(regs);
        AddHistory(registration.RegistrationId, null, "PENDING", user.Username, "Submitted", corr);
        idems.Add(new Idempotency(key, hash, registration.RegistrationId, response, now, "create"));
        if (Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true" && c.Request.Headers["X-Test-Create-Idempotency-Save-Failure"] == "true")
            throw new IOException("Injected idempotency save failure after submitted history was persisted");
        idemStore.Save(idems);
        return Results.Content(response, "application/json", Encoding.UTF8, 201);
    }
    catch (Exception ex)
    {
        regs.RemoveAll(x => x.RegistrationId == registration.RegistrationId);
        idems.RemoveAll(x => x.Key == key);
        if (histories.Count > historyCount) histories.RemoveRange(historyCount, histories.Count - historyCount);
        try { regStore.Save(regs); histStore.Save(histories); idemStore.Save(idems); } catch (Exception rollbackError) { app.Logger.LogError(rollbackError, "Create rollback failed for {RegistrationId}", registration.RegistrationId); }
        app.Logger.LogError(ex, "Could not persist registration {RegistrationId}", registration.RegistrationId);
        return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", "Không thể lưu đơn đăng ký", corr);
    }
});

app.MapGet("/api/registrations/{id}", (string id, HttpContext c) =>
{
    if (!Auth.TryGet(c, out _)) return ApiResults.Unauthorized();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    return CanAccess(c, regs[i].StudentId) ? Results.Ok(regs[i]) : ApiResults.Forbidden();
});
app.MapGet("/api/registrations/student/{studentId}", (string studentId, HttpContext c) =>
    CanAccess(c, studentId) ? Results.Ok(regs.Where(x => x.StudentId.Equals(studentId, StringComparison.OrdinalIgnoreCase))) : (Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized()));
app.MapGet("/api/registrations/{id}/history", (string id, HttpContext c) =>
{
    if (!Auth.TryGet(c, out _)) return ApiResults.Unauthorized();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    return CanAccess(c, regs[i].StudentId) ? Results.Ok(histories.Where(x => x.RegistrationId == regs[i].RegistrationId).OrderBy(x => x.ChangedAt)) : ApiResults.Forbidden();
});

app.MapPut("/api/registrations/{id}/approve", (string id, ReviewDecision? req, HttpContext c) =>
{
    if (!Staff(c)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    var r = regs[i];
    if (r.Status == "APPROVED") return Results.Ok(r);
    if (r.Status != "PENDING") return ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ duyệt đơn PENDING");
    var reason = req?.Reason?.Trim();
    if (!string.IsNullOrEmpty(reason) && (reason.Length < 5 || reason.Length > 500))
        return ApiResults.Error(400, "INVALID_REVIEW_REASON", "Ghi chú xét duyệt cần từ 5 đến 500 ký tự");
    try { SaveTransition(r with { Status = "APPROVED", UpdatedAt = DateTime.UtcNow }, r.Status, Auth.TryGet(c, out var u) ? u.Username : "admin", string.IsNullOrEmpty(reason) ? "Approved" : reason); return Results.Ok(regs[Find(id)]); }
    catch (Exception ex) { app.Logger.LogError(ex, "Approval persistence failed for {RegistrationId}", r.RegistrationId); return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", "Không thể lưu thay đổi"); }
});

app.MapPut("/api/registrations/{id}/reject", (string id, ReviewDecision? req, HttpContext c) =>
{
    if (!Staff(c)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    var r = regs[i];
    if (r.Status != "PENDING") return ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ từ chối đơn PENDING");
    var reason = req?.Reason?.Trim();
    if (string.IsNullOrEmpty(reason)) return ApiResults.Error(400, "REVIEW_REASON_REQUIRED", "Cần nhập lý do từ chối hồ sơ");
    if (reason.Length < 5 || reason.Length > 500) return ApiResults.Error(400, "INVALID_REVIEW_REASON", "Lý do từ chối cần từ 5 đến 500 ký tự");
    try { SaveTransition(r with { Status = "REJECTED", UpdatedAt = DateTime.UtcNow }, r.Status, Auth.TryGet(c, out var u) ? u.Username : "admin", reason); return Results.Ok(regs[Find(id)]); }
    catch (Exception ex) { app.Logger.LogError(ex, "Rejection persistence failed for {RegistrationId}", r.RegistrationId); return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", "Không thể lưu thay đổi"); }
});

app.MapPut("/api/registrations/{id}/cancel", (string id, HttpContext c) =>
{
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    var r = regs[i];
    if (!CanAccess(c, r.StudentId)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    if (r.Status != "PENDING") return ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ hủy đơn PENDING");
    try { SaveTransition(r with { Status = "CANCELLED", UpdatedAt = DateTime.UtcNow }, r.Status, Auth.TryGet(c, out var u) ? u.Username : "student", "Cancelled"); return Results.Ok(regs[Find(id)]); }
    catch (Exception ex) { app.Logger.LogError(ex, "Cancellation persistence failed for {RegistrationId}", r.RegistrationId); return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", "Không thể lưu thay đổi"); }
});

app.MapMethods("/api/registrations/{id}/select-room", new[] { "POST", "PUT" }, async (string id, SelectRoomRequest req, HttpContext c) =>
{
    if (!Auth.TryGet(c, out var user)) return ApiResults.Unauthorized();
    if (user.Role != "STUDENT") return ApiResults.Forbidden();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    var r = regs[i];
    if (!user.StudentId.Equals(r.StudentId, StringComparison.OrdinalIgnoreCase)) return ApiResults.Forbidden();
    if (string.IsNullOrWhiteSpace(req.RoomId)) return ApiResults.Error(400, "ROOM_ID_REQUIRED", "RoomId là bắt buộc");
    var rawKey = c.Request.Headers["Idempotency-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(rawKey))
        return r.Status == "APPROVED"
            ? ApiResults.Error(400, "IDEMPOTENCY_KEY_REQUIRED", "Thiếu Idempotency-Key")
            : ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ chọn phòng sau khi đơn được duyệt");
    var key = $"select:{r.RegistrationId}:{rawKey.Trim()}";
    if (key.Length > 100) return ApiResults.Error(400, "IDEMPOTENCY_KEY_TOO_LONG", "Idempotency-Key quá dài");
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req))));
    if (idems.Any(x => x.Key == key)) return IdempotentReplay(key, hash, "select-room", 200);
    var previousSaga = sagas.LastOrDefault(x => x.Action == "SELECT_ROOM" && x.RegistrationId == r.RegistrationId && x.IdempotencyKey == key);
    if (previousSaga is not null && previousSaga.RequestHash != hash)
        return ApiResults.Error(409, "IDEMPOTENCY_CONFLICT", "Idempotency-Key đã dùng cho nội dung khác");
    if (sagas.Any(x => x.Action == "SELECT_ROOM" && x.RegistrationId == r.RegistrationId && x.State is "PREPARED" or "REMOTE_HELD" or "OUTCOME_UNKNOWN" or "COMPENSATION_REQUIRED"))
    {
        await Reconcile(c);
        i = Find(id);
        if (i >= 0) r = regs[i];
        if (idems.Any(x => x.Key == key)) return IdempotentReplay(key, hash, "select-room", 200);
        if (sagas.Any(x => x.Action == "SELECT_ROOM" && x.RegistrationId == r.RegistrationId && x.State is "PREPARED" or "REMOTE_HELD" or "OUTCOME_UNKNOWN" or "COMPENSATION_REQUIRED"))
            return ApiResults.Error(504, "HOLD_OUTCOME_PENDING", "Kết quả giữ chỗ đang được đối soát; hãy thử lại với cùng Idempotency-Key", r.CorrelationId);
    }
    if (r.Status == "ROOM_HELD" && r.RoomId?.Equals(req.RoomId, StringComparison.OrdinalIgnoreCase) == true)
    {
        try { SaveIdempotency(key, hash, "select-room", r); } catch (Exception ex) { app.Logger.LogError(ex, "Could not save room selection replay"); }
        return Results.Ok(r);
    }
    if (r.Status != "APPROVED") return ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ chọn phòng sau khi đơn được duyệt");

    var eligibility = await GetJson($"{Base("STUDENT_URL")}/api/students/{Uri.EscapeDataString(r.StudentId)}/eligibility", c);
    if (!eligibility.Ok) return ApiResults.Error(eligibility.Status == 404 ? 404 : 502, "STUDENT_SERVICE_ERROR", "Không thể xác minh sinh viên", r.CorrelationId);
    if (!eligibility.Body.TryGetProperty("eligible", out var eligible) || eligible.ValueKind != JsonValueKind.True)
        return ApiResults.Error(409, "STUDENT_NOT_ELIGIBLE", "Sinh viên không đủ điều kiện");
    if (!eligibility.Body.TryGetProperty("student", out var student)
        || !student.TryGetProperty("gender", out var studentGenderValue)
        || studentGenderValue.ValueKind != JsonValueKind.String
        || studentGenderValue.GetString() is not ("Nam" or "Nữ"))
        return ApiResults.Error(409, "STUDENT_GENDER_REQUIRED", "Hồ sơ sinh viên cần có giới tính Nam hoặc Nữ");
    var studentGender = studentGenderValue.GetString()!;
    var roomResult = await GetJson($"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(req.RoomId)}", c);
    if (!roomResult.Ok)
        return ApiResults.Error(roomResult.Status == 404 ? 404 : 502, "ROOM_SERVICE_ERROR", "Không thể xác minh khu vực phòng", r.CorrelationId);
    if (!roomResult.Body.TryGetProperty("gender", out var roomGenderValue)
        || roomGenderValue.ValueKind != JsonValueKind.String
        || roomGenderValue.GetString() is not ("Nam" or "Nữ"))
        return ApiResults.Error(409, "ROOM_GENDER_REQUIRED", "Phòng chưa được phân khu Nam hoặc Nữ");
    if (!string.Equals(studentGender, roomGenderValue.GetString(), StringComparison.OrdinalIgnoreCase))
        return ApiResults.Error(409, "GENDER_MISMATCH", "Bạn chỉ có thể chọn khu vực dành cho giới tính của mình");

    var reservationRequestId = "HLD-" + Guid.NewGuid().ToString("N");
    var operationId = "SAGA-" + Guid.NewGuid().ToString("N");
    var saga = new SagaJournal(operationId, r.RegistrationId, "SELECT_ROOM", "PREPARED", reservationRequestId, req.RoomId, r.StudentId, r.CorrelationId, DateTime.UtcNow, DateTime.UtcNow, null, key, hash);
    try { SaveSaga(saga); }
    catch (Exception ex) { app.Logger.LogError(ex, "Could not journal room selection for {RegistrationId}", r.RegistrationId); return ApiResults.Error(500, "SAGA_JOURNAL_FAILED", "Không thể bắt đầu chọn phòng"); }

    var holdSeconds = HoldTtlSeconds();
    if (Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true" && int.TryParse(c.Request.Headers["X-Test-Hold-Seconds"], out var testSeconds))
        holdSeconds = Math.Clamp(testSeconds, 1, 24 * 60 * 60);
    var reserve = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(req.RoomId)}/reserve", new { studentId = r.StudentId, requestId = reservationRequestId, registrationId = r.RegistrationId, expiresAt = DateTime.UtcNow.AddSeconds(holdSeconds), gender = studentGender }, c, true);
    if (!reserve.Ok)
    {
        var failed = saga with { State = reserve.Status == 504 ? "OUTCOME_UNKNOWN" : "FAILED", Error = reserve.Error, UpdatedAt = DateTime.UtcNow };
        try { SaveSaga(failed); } catch (Exception ex) { app.Logger.LogError(ex, "Could not update saga after reserve failure"); }
        var statusCode = reserve.Status == 409 ? 409 : reserve.Status == 504 ? 504 : 502;
        return ApiResults.Error(statusCode, reserve.Status == 409 ? "ROOM_UNAVAILABLE" : reserve.Status == 504 ? "HOLD_OUTCOME_UNKNOWN" : "DORMITORY_SERVICE_ERROR", "Không thể xác nhận kết quả giữ phòng", r.CorrelationId);
    }
    try { saga = saga with { State = "REMOTE_HELD", UpdatedAt = DateTime.UtcNow }; SaveSaga(saga); }
    catch (Exception ex) { app.Logger.LogError(ex, "Could not record remote hold for {RegistrationId}", r.RegistrationId); }

    var expiresAt = reserve.Body.TryGetProperty("expiresAt", out var expires) && expires.ValueKind == JsonValueKind.String ? expires.GetDateTime() : DateTime.UtcNow.AddHours(24);
    var held = r with { RoomId = req.RoomId, ReservationRequestId = reservationRequestId, ReservedUntil = expiresAt, Status = "ROOM_HELD", UpdatedAt = DateTime.UtcNow };
    try
    {
        if (Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true" && c.Request.Headers["X-Test-Registration-Save-Failure"] == "true")
            throw new IOException("Injected failure before saving registration after remote hold");
        SaveTransition(held, r.Status, user.Username, "Room selected and held");
        SaveIdempotency(key, hash, "select-room", held);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Local save failed after room hold for {RegistrationId}", r.RegistrationId);
        var release = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(req.RoomId)}/release", new { studentId = r.StudentId, requestId = reservationRequestId, registrationId = r.RegistrationId }, c, true);
        if (release.Ok)
        {
            try
            {
                var current = regs[Find(r.RegistrationId)];
                if (current.Status == "ROOM_HELD" && current.ReservationRequestId == reservationRequestId)
                    SaveTransition(current with { Status = "APPROVED", RoomId = null, ReservationRequestId = null, ReservedUntil = null }, current.Status, "system", "Room hold compensated after persistence failure");
            }
            catch (Exception rollbackError) { app.Logger.LogError(rollbackError, "Could not reopen registration after compensation"); }
        }
        try { SaveSaga(saga with { State = release.Ok ? "COMPENSATED" : "COMPENSATION_REQUIRED", Error = release.Ok ? null : release.Error, UpdatedAt = DateTime.UtcNow }); } catch (Exception sagaError) { app.Logger.LogError(sagaError, "Compensation status save failed"); }
        return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", release.Ok ? "Chỗ đã được giải phóng do lỗi lưu đơn" : "Đang cần đối soát chỗ đã giữ", r.CorrelationId);
    }
    // The held registration and replay result are durable. A journal-marker failure
    // must not undo that committed result; reconciliation can finish the marker.
    try
    {
        if (Environment.GetEnvironmentVariable("DORM_ENABLE_TEST_FAULTS") == "true" && c.Request.Headers["X-Test-Saga-Completion-Save-Failure"] == "true")
            throw new IOException("Injected journal completion failure after room selection committed");
        SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
    }
    catch (Exception ex) { app.Logger.LogError(ex, "Room selection committed; saga completion marker will be reconciled for {RegistrationId}", r.RegistrationId); }
    return Results.Content(JsonSerializer.Serialize(held, JsonOpts.Options), "application/json", Encoding.UTF8, 200);
});

app.MapPut("/api/registrations/{id}/confirm-room", async (string id, HttpContext c) =>
{
    if (!Auth.TryGet(c, out var caller)) return ApiResults.Unauthorized();
    var i = Find(id);
    if (i < 0) return ApiResults.Error(404, "REGISTRATION_NOT_FOUND", "Không tìm thấy đơn");
    var r = regs[i];
    if (!(Staff(c) || caller.Role == "STUDENT" && caller.StudentId.Equals(r.StudentId, StringComparison.OrdinalIgnoreCase))) return ApiResults.Forbidden();
    if (r.Status == "ALLOCATED") return Results.Ok(r);
    if (r.Status != "ROOM_HELD" || string.IsNullOrWhiteSpace(r.RoomId) || string.IsNullOrWhiteSpace(r.ReservationRequestId))
        return ApiResults.Error(409, "INVALID_STATUS_TRANSITION", "Chỉ xác nhận chỗ đã được giữ");

    var saga = new SagaJournal("SAGA-" + Guid.NewGuid().ToString("N"), r.RegistrationId, "CONFIRM_ROOM", "PREPARED", r.ReservationRequestId, r.RoomId, r.StudentId, r.CorrelationId, DateTime.UtcNow, DateTime.UtcNow);
    try { SaveSaga(saga); }
    catch (Exception ex) { app.Logger.LogError(ex, "Could not journal room confirmation"); return ApiResults.Error(500, "SAGA_JOURNAL_FAILED", "Không thể bắt đầu xác nhận chỗ"); }

    var confirm = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(r.RoomId)}/confirm", new { studentId = r.StudentId, requestId = r.ReservationRequestId, registrationId = r.RegistrationId }, c, true);
    if (!confirm.Ok)
    {
        try { SaveSaga(saga with { State = confirm.Status == 504 ? "OUTCOME_UNKNOWN" : "FAILED", Error = confirm.Error, UpdatedAt = DateTime.UtcNow }); } catch (Exception ex) { app.Logger.LogError(ex, "Confirmation saga update failed"); }
        var statusCode = confirm.Status == 409 ? 409 : confirm.Status == 504 ? 504 : 502;
        return ApiResults.Error(statusCode, confirm.Status == 409 ? "HOLD_NOT_ACTIVE" : confirm.Status == 504 ? "CONFIRMATION_OUTCOME_UNKNOWN" : "DORMITORY_SERVICE_ERROR", "Không thể xác nhận kết quả chỗ ở", r.CorrelationId);
    }
    try
    {
        SaveSaga(saga with { State = "REMOTE_CONFIRMED", UpdatedAt = DateTime.UtcNow });
        SaveTransition(r with { Status = "ALLOCATED", UpdatedAt = DateTime.UtcNow }, r.Status, Auth.TryGet(c, out var u) ? u.Username : "admin", "Accommodation confirmed");
        SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
        return Results.Ok(regs[Find(id)]);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Local save failed after room confirmation for {RegistrationId}", r.RegistrationId);
        return ApiResults.Error(500, "REGISTRATION_PERSISTENCE_FAILED", "Xác nhận đã gửi, hệ thống đang đối soát", r.CorrelationId);
    }
});

async Task<List<object>> Reconcile(HttpContext? caller)
{
    var outcomes = new List<object>();
    foreach (var legacy in regs.Where(x => x.Status == "PENDING" && x.RoomId is not null).ToArray())
    {
        var oldRequestId = legacy.ReservationRequestId ?? legacy.RequestId;
        var release = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(legacy.RoomId!)}/release", new { studentId = legacy.StudentId, requestId = oldRequestId, registrationId = legacy.RegistrationId }, caller, true);
        if (release.Ok || release.Status == 404)
        {
            try { SaveTransition(legacy with { RoomId = null, ReservationRequestId = null, ReservedUntil = null }, legacy.Status, "system", "Legacy pending hold released during flow migration"); } catch (Exception ex) { app.Logger.LogError(ex, "Legacy hold migration save failed"); }
        }
        outcomes.Add(new { registrationId = legacy.RegistrationId, status = release.Ok ? "LEGACY_HOLD_RELEASED" : "UNKNOWN" });
    }

    foreach (var saga in sagas.Where(x => x.State is "PREPARED" or "REMOTE_HELD" or "OUTCOME_UNKNOWN" or "COMPENSATION_REQUIRED" or "REMOTE_CONFIRMED").ToArray())
    {
        var probe = await GetJson($"{Base("DORM_URL")}/api/reservations/{Uri.EscapeDataString(saga.ReservationRequestId)}", caller, true);
        // A timeout can precede a delayed remote commit. Reuse the journaled request ID;
        // never infer that the operation failed merely because an immediate probe is 404.
        if (probe.Status == 404 && saga.Action == "SELECT_ROOM" && saga.State is "PREPARED" or "OUTCOME_UNKNOWN")
            probe = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(saga.RoomId)}/reserve", new { studentId = saga.StudentId, requestId = saga.ReservationRequestId, registrationId = saga.RegistrationId, expiresAt = DateTime.UtcNow.AddSeconds(HoldTtlSeconds()) }, caller, true);
        var remoteStatus = probe.Ok && probe.Body.TryGetProperty("status", out var statusElement) ? statusElement.GetString() : null;
        var regIndex = Find(saga.RegistrationId);
        if (regIndex < 0) { outcomes.Add(new { saga.OperationId, status = "REGISTRATION_MISSING" }); continue; }
        var current = regs[regIndex];
        if (saga.Action == "SELECT_ROOM" && saga.State == "COMPENSATION_REQUIRED" && remoteStatus == "HELD")
        {
            var release = await SendJson(HttpMethod.Post, $"{Base("DORM_URL")}/api/rooms/{Uri.EscapeDataString(saga.RoomId)}/release", new { studentId = saga.StudentId, requestId = saga.ReservationRequestId, registrationId = saga.RegistrationId }, caller, true);
            if (release.Ok)
            {
                try
                {
                    if (current.Status == "ROOM_HELD" && current.ReservationRequestId == saga.ReservationRequestId)
                        SaveTransition(current with { Status = "APPROVED", RoomId = null, ReservationRequestId = null, ReservedUntil = null }, current.Status, "system", "Pending hold compensation completed");
                    SaveSaga(saga with { State = "COMPENSATED", UpdatedAt = DateTime.UtcNow });
                }
                catch (Exception ex) { app.Logger.LogError(ex, "Could not persist completed hold compensation"); }
            }
        }
        else if (saga.Action == "SELECT_ROOM" && remoteStatus == "HELD" && current.Status == "APPROVED")
        {
            var until = probe.Body.TryGetProperty("expiresAt", out var exp) && exp.ValueKind == JsonValueKind.String ? exp.GetDateTime() : DateTime.UtcNow.AddHours(24);
            try
            {
                SaveTransition(current with { Status = "ROOM_HELD", RoomId = saga.RoomId, ReservationRequestId = saga.ReservationRequestId, ReservedUntil = until }, current.Status, "system", "Room hold recovered by reconciliation");
                if (!string.IsNullOrWhiteSpace(saga.IdempotencyKey) && !string.IsNullOrWhiteSpace(saga.RequestHash))
                    SaveIdempotency(saga.IdempotencyKey, saga.RequestHash, "select-room", regs[Find(saga.RegistrationId)]);
                SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
            }
            catch (Exception ex) { app.Logger.LogError(ex, "Could not apply recovered hold"); }
        }
        else if (saga.Action == "SELECT_ROOM" && remoteStatus == "HELD" && current.Status == "ROOM_HELD" && current.ReservationRequestId == saga.ReservationRequestId)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(saga.IdempotencyKey) && !string.IsNullOrWhiteSpace(saga.RequestHash))
                    SaveIdempotency(saga.IdempotencyKey, saga.RequestHash, "select-room", current);
                SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
            }
            catch (Exception ex) { app.Logger.LogError(ex, "Could not finish recovered room selection"); }
        }
        else if (saga.Action == "SELECT_ROOM" && (remoteStatus is "RELEASED" or null) && current.Status == "APPROVED")
        {
            if (remoteStatus == "RELEASED") SaveSaga(saga with { State = "COMPENSATED", UpdatedAt = DateTime.UtcNow });
            else if (probe.Status is 400 or 409) SaveSaga(saga with { State = "FAILED", UpdatedAt = DateTime.UtcNow });
        }
        else if (saga.Action == "SELECT_ROOM" && remoteStatus == "RELEASED" && current.Status == "ROOM_HELD" && current.ReservationRequestId == saga.ReservationRequestId)
        {
            try
            {
                SaveTransition(current with { Status = "APPROVED", RoomId = null, ReservationRequestId = null, ReservedUntil = null }, current.Status, "system", "Room hold expired or was released; selection reopened");
                SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
            }
            catch (Exception ex) { app.Logger.LogError(ex, "Could not reopen expired room hold"); }
        }
        else if (saga.Action == "CONFIRM_ROOM" && remoteStatus == "CONFIRMED" && current.Status == "ROOM_HELD")
        {
            try
            {
                SaveTransition(current with { Status = "ALLOCATED" }, current.Status, "system", "Room confirmation recovered by reconciliation");
                SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
            }
            catch (Exception ex) { app.Logger.LogError(ex, "Could not apply recovered room confirmation"); }
        }
        else if (saga.Action == "CONFIRM_ROOM" && remoteStatus == "CONFIRMED" && current.Status == "ALLOCATED")
        {
            SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
        }
        else if (saga.Action == "CONFIRM_ROOM" && remoteStatus == "RELEASED" && current.Status == "ROOM_HELD")
        {
            try
            {
                SaveTransition(current with { Status = "APPROVED", RoomId = null, ReservationRequestId = null, ReservedUntil = null }, current.Status, "system", "Room hold expired before confirmation");
                SaveSaga(saga with { State = "COMPLETED", UpdatedAt = DateTime.UtcNow });
            }
            catch (Exception ex) { app.Logger.LogError(ex, "Could not reopen expired room hold"); }
        }
        outcomes.Add(new { saga.OperationId, status = remoteStatus ?? (probe.Status == 404 ? "NOT_FOUND" : "UNKNOWN") });
    }

    foreach (var held in regs.Where(x => x.Status == "ROOM_HELD" && x.ReservationRequestId is not null && !sagas.Any(s => s.ReservationRequestId == x.ReservationRequestId && s.State is "PREPARED" or "REMOTE_HELD" or "OUTCOME_UNKNOWN" or "COMPENSATION_REQUIRED" or "REMOTE_CONFIRMED")).ToArray())
    {
        var probe = await GetJson($"{Base("DORM_URL")}/api/reservations/{Uri.EscapeDataString(held.ReservationRequestId!)}", caller, true);
        if (probe.Ok && probe.Body.TryGetProperty("status", out var status) && status.GetString() == "RELEASED")
        {
            try { SaveTransition(held with { Status = "APPROVED", RoomId = null, ReservationRequestId = null, ReservedUntil = null }, held.Status, "system", "Room hold expired or was released; selection reopened"); }
            catch (Exception ex) { app.Logger.LogError(ex, "Expiry transition save failed"); }
        }
        outcomes.Add(new { registrationId = held.RegistrationId, status = probe.Ok && probe.Body.TryGetProperty("status", out var currentStatus) ? currentStatus.GetString() : "UNKNOWN" });
    }
    return outcomes;
}

app.MapPost("/api/registrations/reconcile", async (HttpContext c) =>
{
    if (!Staff(c)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    return Results.Ok(await Reconcile(c));
});

var expiryRunning = 0;
using var expiryTimer = new Timer(async _ =>
{
    if (Interlocked.Exchange(ref expiryRunning, 1) == 1) return;
    try
    {
        await writeGate.WaitAsync();
        try { await Reconcile(null); }
        finally { writeGate.Release(); }
    }
    catch (Exception ex) { app.Logger.LogError(ex, "Registration reconciliation failed"); }
    finally { Interlocked.Exchange(ref expiryRunning, 0); }
}, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

app.Run();
