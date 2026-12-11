using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using MySqlConnector;

namespace Dormitory.Common;

public record UserPrincipal(string UserId,string StudentId,string Username,string Role);
public static class Auth
{
    public static bool IsSupportedRole(string role) => role is "STUDENT" or "ADMIN";
    private static readonly byte[] Key=Encoding.UTF8.GetBytes(Environment.GetEnvironmentVariable("DORM_JWT_SECRET") ?? "dormitory-dev-secret-change-me");
    public static string CreateToken(string userId,string studentId,string username,string role)
    {
        if (!IsSupportedRole(role)) throw new ArgumentException("Unsupported account role", nameof(role));
        var payload=new {sub=userId,studentId,username,role,exp=DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()};
        var head=Base64(JsonSerializer.SerializeToUtf8Bytes(new {alg="HS256",typ="JWT"}));var body=Base64(JsonSerializer.SerializeToUtf8Bytes(payload));var signing=head+"."+body;return signing+"."+Base64(Hmac(Encoding.UTF8.GetBytes(signing)));
    }
    public static bool TryGet(HttpContext ctx,out UserPrincipal user)
    {
        user=new("","","",""); var h=ctx.Request.Headers.Authorization.ToString(); if(!h.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)) return false;
        var parts=h[7..].Split('.'); if(parts.Length!=3) return false;var signing=parts[0]+"."+parts[1];try{if(!CryptographicOperations.FixedTimeEquals(Hmac(Encoding.UTF8.GetBytes(signing)),Decode(parts[2]))) return false;}catch{return false;}
        try { var header=JsonDocument.Parse(Decode(parts[0]));if(header.RootElement.GetProperty("alg").GetString()!="HS256")return false;var doc=JsonDocument.Parse(Decode(parts[1])); var root=doc.RootElement; if(root.GetProperty("exp").GetInt64()<DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false; var role=root.GetProperty("role").GetString()??""; if (!IsSupportedRole(role)) return false; user=new(root.GetProperty("sub").GetString()??"",root.GetProperty("studentId").GetString()??"",root.GetProperty("username").GetString()??"",role); return true; } catch { return false; }
    }
    public static bool IsRole(HttpContext c,params string[] roles)=>TryGet(c,out var u)&&roles.Contains(u.Role,StringComparer.OrdinalIgnoreCase);
    public static string Base64(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static byte[] Decode(string s)=>Convert.FromBase64String(s.Replace('-','+').Replace('_','/')+new string('=',(4-s.Length%4)%4));
    private static byte[] Hmac(byte[] b)=>new HMACSHA256(Key).ComputeHash(b);
}
public static class JsonOpts { public static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web){WriteIndented=true,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull}; }
// Used only between backend processes. Browser tokens never authorize reservation mutations.
public static class ServiceAuth
{
    public static string Secret => Environment.GetEnvironmentVariable("DORM_SERVICE_SECRET") ?? "dormitory-service-dev-secret-change-me";
    public static bool IsInternal(HttpContext context)
    {
        var supplied = context.Request.Headers["X-Service-Key"].ToString();
        return !string.IsNullOrEmpty(supplied) && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(Secret));
    }
}
public sealed class MySqlStore<T> where T:class
{
    private readonly string _service; private readonly string _table; private readonly object _gate=new(); private readonly string _mysql;
    public MySqlStore(string service,string file)
    {
        _service=service; _table=TableFor(file);
        var configured=Environment.GetEnvironmentVariable("DORM_MYSQL_CONNECTION");
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException("MySQL is required. Configure DORM_MYSQL_CONNECTION before starting the service.");
        try
        {
            var builder=new MySqlConnectionStringBuilder(configured);
            if (string.IsNullOrWhiteSpace(builder.Server)) throw new InvalidOperationException("Server is required.");
            builder.Database="";
            _mysql=builder.ConnectionString;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException("DORM_MYSQL_CONNECTION is not a valid MySQL connection string.", ex);
        }
    }
    private static string TableFor(string file)=>file switch { "students.json"=>"Students", "accounts.json"=>"UserAccounts", "rooms.json"=>"Rooms", "reservations.json"=>"Reservations", "buildings.json"=>"Buildings", "registrations.json"=>"Registrations", "history.json"=>"RegistrationHistory", "idempotency.json"=>"IdempotencyKeys", "journal.json"=>"SagaJournal", "state.json"=>"RegistrationState", _=>"ServiceRecords" };
    private string Database
    {
        get
        {
            var baseName=_service switch { "student"=>"student_db", "dormitory"=>"dormitory_db", _=>"registration_db" };
            var prefix=Environment.GetEnvironmentVariable("DORM_MYSQL_DATABASE_PREFIX");
            if (string.IsNullOrWhiteSpace(prefix)) return baseName;
            if (!System.Text.RegularExpressions.Regex.IsMatch(prefix, @"^[a-zA-Z][a-zA-Z0-9_]{0,30}$"))
                throw new InvalidOperationException("DORM_MYSQL_DATABASE_PREFIX must contain only letters, digits and underscores and start with a letter.");
            return prefix+"_"+baseName;
        }
    }
    private MySqlConnection OpenMySql(){ var connection=new MySqlConnection(_mysql); try { connection.Open(); if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DORM_MYSQL_DATABASE_PREFIX"))) { using var db=connection.CreateCommand(); db.CommandText=$"CREATE DATABASE IF NOT EXISTS `{Database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;"; db.ExecuteNonQuery(); } connection.ChangeDatabase(Database); using var cmd=connection.CreateCommand(); cmd.CommandText=$"CREATE TABLE IF NOT EXISTS `{_table}` (`RecordKey` VARCHAR(100) NOT NULL PRIMARY KEY, `DataJson` JSON NOT NULL) ENGINE=InnoDB;"; cmd.ExecuteNonQuery(); return connection; } catch { connection.Dispose(); throw; } }
    public List<T> Load(){ lock(_gate){ using var con=OpenMySql();using var cmd=con.CreateCommand();cmd.CommandText=$"SELECT `DataJson` FROM `{_table}` ORDER BY `RecordKey`;";using var reader=cmd.ExecuteReader();var rows=new List<T>();while(reader.Read()){var value=reader.GetString(0);var item=JsonSerializer.Deserialize<T>(value,JsonOpts.Options);if(item is not null)rows.Add(item);}return rows; } }
    private string KeyOf(T item)
    {
        // Related entities contain StudentId too; use each table's own primary key.
        var property = _table switch
        {
            "Students" => "StudentId", "UserAccounts" => "AccountId", "Rooms" => "RoomId",
            "Reservations" => "ReservationId", "Buildings" => "BuildingId", "Registrations" => "RegistrationId",
            "RegistrationHistory" => "HistoryId", "IdempotencyKeys" => "Key", "SagaJournal" => "OperationId",
            "RegistrationState" => "StateId", _ => "Key"
        };
        var value = typeof(T).GetProperty(property)?.GetValue(item)?.ToString();
        return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException($"{typeof(T).Name} is missing primary key {property}");
    }
    public void Save(List<T> items){ lock(_gate){using var con=OpenMySql();using var tx=con.BeginTransaction();using(var clear=con.CreateCommand()){clear.Transaction=tx;clear.CommandText=$"DELETE FROM `{_table}`;";clear.ExecuteNonQuery();}foreach(var item in items){using var cmd=con.CreateCommand();cmd.Transaction=tx;cmd.CommandText=$"INSERT INTO `{_table}` (`RecordKey`,`DataJson`) VALUES (@key,@json);";cmd.Parameters.AddWithValue("@key",KeyOf(item));cmd.Parameters.AddWithValue("@json",JsonSerializer.Serialize(item,JsonOpts.Options));cmd.ExecuteNonQuery();}tx.Commit(); } }
    public List<T> ReadWrite(Func<List<T>,List<T>> action){ lock(_gate){ var x=Load(); var y=action(x); Save(y); return y; } }
}
public static class ApiResults
{
    public static IResult Unauthorized()=>Results.Json(new {code="UNAUTHORIZED",message="Authentication required"},statusCode:401);
    public static IResult Forbidden()=>Results.Json(new {code="FORBIDDEN",message="Insufficient role"},statusCode:403);
    public static IResult Error(int status,string code,string message,string? correlationId=null)=>Results.Json(new {code,message,correlationId},statusCode:status);
}





