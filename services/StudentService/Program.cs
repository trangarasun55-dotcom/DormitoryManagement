using Dormitory.Common;
using StudentService;
using System.Text.Json;
using System.Security.Cryptography;
var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("STUDENT_URL")??"http://localhost:5001");
builder.Services.AddCors(o=>o.AddDefaultPolicy(p=>p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
var app=builder.Build(); app.UseCors();
// The stores below share in-memory lists. Serialize API access so duplicate checks,
// mutations, persistence and rollback observe one consistent snapshot.
var dataGate = new SemaphoreSlim(1, 1);
app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/api") || context.Request.Method == "OPTIONS") { await next(); return; }
    await dataGate.WaitAsync(context.RequestAborted);
    try { await next(); }
    finally { dataGate.Release(); }
});
var studentsStore=new MySqlStore<Student>("student","students.json"); var accountsStore=new MySqlStore<Account>("student","accounts.json");
var students=studentsStore.Load();
// Add missing demonstration records only; preserve edited profiles, student codes,
// extra user-created students and all existing accounts across restarts.
var studentCatalogChanged = false;
foreach (var seed in SeedCatalog.Read<Student>(typeof(Student).Assembly, "StudentService.Seed.students.json"))
{
    if (students.Any(student => student.StudentId.Equals(seed.StudentId, StringComparison.OrdinalIgnoreCase)
        || student.StudentCode.Equals(seed.StudentCode, StringComparison.OrdinalIgnoreCase))) continue;
    students.Add(seed);
    studentCatalogChanged = true;
}
if (studentCatalogChanged) studentsStore.Save(students);
var accounts=accountsStore.Load();
if(accounts.Count==0)
{
    accounts=SeedCatalog.Read<Account>(typeof(Student).Assembly,"StudentService.Seed.accounts.json");
    accountsStore.Save(accounts);
}
// Preserve an existing installation's account identifiers, credentials and active
// flags while merging the former staff role into the single administrator role.
var accountRolesChanged=false;
for(var index=0;index<accounts.Count;index++)
{
    if(!accounts[index].Role.Equals("MANAGER",StringComparison.OrdinalIgnoreCase)) continue;
    accounts[index]=accounts[index] with {Role="ADMIN"};
    accountRolesChanged=true;
}
if(accountRolesChanged) accountsStore.Save(accounts);
static bool OwnOrStaff(HttpContext c,string id){ if(!Auth.TryGet(c,out var u)) return false; return u.Role == "ADMIN" || u.StudentId.Equals(id,StringComparison.OrdinalIgnoreCase)||u.UserId.Equals(id,StringComparison.OrdinalIgnoreCase); }
app.MapGet("/health",()=>new {service="Student Service",status="UP",port=5001});
app.MapPost("/api/auth/login",(LoginRequest req)=>{var a=accounts.FirstOrDefault(x=>x.Username.Equals(req.Username,StringComparison.OrdinalIgnoreCase)&&x.IsActive); if(a is null||!Auth.IsSupportedRole(a.Role)||!Passwords.Verify(req.Password,a.PasswordHash))return ApiResults.Error(401,"INVALID_CREDENTIALS","Tên đăng nhập hoặc mật khẩu không đúng"); var s=students.FirstOrDefault(x=>x.StudentId==a.StudentId); var token=Auth.CreateToken(a.AccountId,a.StudentId??"",a.Username,a.Role); return Results.Ok(new {token,user=new {id=a.AccountId,studentId=a.StudentId,username=a.Username,role=a.Role,fullName=s?.FullName}});});
app.MapGet("/api/auth/me",(HttpContext c)=>Auth.TryGet(c,out var u)?Results.Ok(u):ApiResults.Unauthorized());
app.MapGet("/api/students",(HttpContext c)=>{if(!Auth.IsRole(c,"ADMIN")) return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized(); return Results.Ok(students);});
app.MapGet("/api/students/{id}",(string id,HttpContext c)=>{if(!OwnOrStaff(c,id)) return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized(); var s=students.FirstOrDefault(x=>x.StudentId.Equals(id,StringComparison.OrdinalIgnoreCase)); return s is null?ApiResults.Error(404,"STUDENT_NOT_FOUND","Không tìm thấy sinh viên"):Results.Ok(s);});
app.MapGet("/api/students/{id}/eligibility",(string id,HttpContext c)=>{if(!OwnOrStaff(c,id))return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized();var s=students.FirstOrDefault(x=>x.StudentId.Equals(id,StringComparison.OrdinalIgnoreCase)); if(s is null)return ApiResults.Error(404,"STUDENT_NOT_FOUND","Không tìm thấy sinh viên"); var eligible=s.Status=="ACTIVE"; return Results.Ok(new {eligible,reason=eligible?"Đủ điều kiện đăng ký":"Hồ sơ không ở trạng thái ACTIVE",student=s});});
app.MapPost("/api/students", (StudentWrite req, HttpContext c) =>
{
    if (!Auth.IsRole(c, "ADMIN")) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    if (string.IsNullOrWhiteSpace(req.StudentCode) || string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(req.Email))
        return ApiResults.Error(400, "VALIDATION_ERROR", "Thiếu trường bắt buộc");
    if (students.Any(x => x.StudentCode == req.StudentCode)) return ApiResults.Error(409, "DUPLICATE_STUDENT", "Mã sinh viên đã tồn tại");
    var id = "SV-" + Guid.NewGuid().ToString("N");
    var student = new Student(id, req.StudentCode, req.FullName, req.DateOfBirth, req.Gender, req.Email, req.Phone, req.ClassName, req.Faculty, req.Address);
    students.Add(student);
    try { studentsStore.Save(students); }
    catch (Exception ex)
    {
        students.Remove(student);
        app.Logger.LogError(ex, "Student creation persistence failed for {StudentId}", id);
        return ApiResults.Error(500, "STUDENT_PERSISTENCE_FAILED", "Không thể lưu hồ sơ sinh viên");
    }
    return Results.Created($"/api/students/{id}", student);
});
app.MapPut("/api/students/{id}", (string id, StudentWrite req, HttpContext c) =>
{
    if (!OwnOrStaff(c, id)) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    var i = students.FindIndex(x => x.StudentId.Equals(id, StringComparison.OrdinalIgnoreCase));
    if (i < 0) return ApiResults.Error(404, "STUDENT_NOT_FOUND", "Không tìm thấy sinh viên");
    if (string.IsNullOrWhiteSpace(req.StudentCode) || string.IsNullOrWhiteSpace(req.FullName) || string.IsNullOrWhiteSpace(req.Email))
        return ApiResults.Error(400, "VALIDATION_ERROR", "Thiếu trường bắt buộc");
    if (students.Any(x => !x.StudentId.Equals(id, StringComparison.OrdinalIgnoreCase) && x.StudentCode == req.StudentCode))
        return ApiResults.Error(409, "DUPLICATE_STUDENT", "Mã sinh viên đã tồn tại");
    var old = students[i];
    students[i] = old with { StudentCode = req.StudentCode, FullName = req.FullName, DateOfBirth = req.DateOfBirth, Gender = req.Gender, Email = req.Email, Phone = req.Phone, ClassName = req.ClassName, Faculty = req.Faculty, Address = req.Address, UpdatedAt = DateTime.UtcNow };
    try { studentsStore.Save(students); }
    catch (Exception ex)
    {
        students[i] = old;
        app.Logger.LogError(ex, "Student update persistence failed for {StudentId}", id);
        return ApiResults.Error(500, "STUDENT_PERSISTENCE_FAILED", "Không thể lưu hồ sơ sinh viên");
    }
    return Results.Ok(students[i]);
});
app.MapPatch("/api/students/{id}/status",(string id,JsonElement body,HttpContext c)=>{if(!Auth.IsRole(c,"ADMIN"))return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized();var status=body.TryGetProperty("status",out var x)?x.GetString():null;var i=students.FindIndex(s=>s.StudentId==id);if(i<0)return ApiResults.Error(404,"STUDENT_NOT_FOUND","Không tìm thấy"); if(status is not ("ACTIVE" or "INACTIVE" or "SUSPENDED"))return ApiResults.Error(400,"INVALID_STATUS","Trạng thái không hợp lệ");students[i]=students[i] with {Status=status,UpdatedAt=DateTime.UtcNow};studentsStore.Save(students);return Results.Ok(students[i]);});
app.MapGet("/api/accounts",(HttpContext c)=>{if(!Auth.IsRole(c,"ADMIN"))return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized();return Results.Ok(accounts.Select(a=>new {a.AccountId,a.StudentId,a.Username,a.Role,a.IsActive}));});
app.MapPost("/api/accounts",(AccountWrite req,HttpContext c)=>{if(!Auth.IsRole(c,"ADMIN"))return Auth.TryGet(c,out _)?ApiResults.Forbidden():ApiResults.Unauthorized();if(!Auth.IsSupportedRole(req.Role)||string.IsNullOrWhiteSpace(req.Username)||req.Password is null||req.Password.Length<8)return ApiResults.Error(400,"VALIDATION_ERROR","Tài khoản cần vai trò hợp lệ và mật khẩu tối thiểu 8 ký tự");if(req.Role=="STUDENT"&&!students.Any(s=>s.StudentId==req.StudentId))return ApiResults.Error(400,"STUDENT_NOT_FOUND","Tài khoản sinh viên cần hồ sơ sinh viên");if(accounts.Any(x=>x.Username.Equals(req.Username,StringComparison.OrdinalIgnoreCase)))return ApiResults.Error(409,"USERNAME_EXISTS","Tên đăng nhập đã tồn tại");var a=new Account("A-"+Guid.NewGuid().ToString("N")[..10],req.StudentId,req.Username,Passwords.Hash(req.Password),req.Role,req.IsActive);accounts.Add(a);accountsStore.Save(accounts);return Results.Created($"/api/accounts/{a.AccountId}",new {a.AccountId,a.StudentId,a.Username,a.Role,a.IsActive});});
app.MapPut("/api/accounts/{id}", (string id, AccountWrite req, HttpContext c) =>
{
    if (!Auth.IsRole(c, "ADMIN")) return Auth.TryGet(c, out _) ? ApiResults.Forbidden() : ApiResults.Unauthorized();
    var i = accounts.FindIndex(x => x.AccountId == id);
    if (i < 0) return ApiResults.Error(404, "ACCOUNT_NOT_FOUND", "Không tìm thấy tài khoản");
    if (!Auth.IsSupportedRole(req.Role)) return ApiResults.Error(400, "INVALID_ROLE", "Vai trò không hợp lệ");
    if (string.IsNullOrWhiteSpace(req.Username)) return ApiResults.Error(400, "VALIDATION_ERROR", "Tên đăng nhập là bắt buộc");
    if (req.Role == "STUDENT" && !students.Any(s => s.StudentId == req.StudentId))
        return ApiResults.Error(400, "STUDENT_NOT_FOUND", "Tài khoản sinh viên cần hồ sơ sinh viên");
    if (accounts.Any(x => x.AccountId != id && x.Username.Equals(req.Username, StringComparison.OrdinalIgnoreCase)))
        return ApiResults.Error(409, "USERNAME_EXISTS", "Tên đăng nhập đã tồn tại");
    if (!string.IsNullOrEmpty(req.Password) && req.Password.Length < 8) return ApiResults.Error(400, "VALIDATION_ERROR", "Mật khẩu tối thiểu 8 ký tự");
    var old = accounts[i];
    var account = old with { Username = req.Username, StudentId = req.StudentId, Role = req.Role, IsActive = req.IsActive, PasswordHash = string.IsNullOrEmpty(req.Password) ? old.PasswordHash : Passwords.Hash(req.Password) };
    accounts[i] = account;
    try { accountsStore.Save(accounts); }
    catch (Exception ex)
    {
        accounts[i] = old;
        app.Logger.LogError(ex, "Account update persistence failed for {AccountId}", id);
        return ApiResults.Error(500, "ACCOUNT_PERSISTENCE_FAILED", "Không thể lưu tài khoản");
    }
    return Results.Ok(new { account.AccountId, account.StudentId, account.Username, account.Role, account.IsActive });
});
app.Run();






