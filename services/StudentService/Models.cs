using System.Security.Cryptography;
namespace StudentService;
record Student(string StudentId,string StudentCode,string FullName,string? DateOfBirth,string? Gender,string Email,string? Phone,string? ClassName,string? Faculty,string? Address,string Status="ACTIVE",DateTime? CreatedAt=null,DateTime? UpdatedAt=null);
record Account(string AccountId,string? StudentId,string Username,string PasswordHash,string Role,bool IsActive=true);
record LoginRequest(string Username,string Password); record StudentWrite(string StudentCode,string FullName,string? DateOfBirth,string? Gender,string Email,string? Phone,string? ClassName,string? Faculty,string? Address);
static class Passwords
{
    public static string Hash(string password){var salt=RandomNumberGenerator.GetBytes(16);var hash=Rfc2898DeriveBytes.Pbkdf2(password,salt,120000,HashAlgorithmName.SHA256,32);return $"PBKDF2$120000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";}
    public static bool Verify(string password,string encoded){try{var p=encoded.Split('$');if(p.Length!=4||p[0]!="PBKDF2")return false;var expected=Convert.FromBase64String(p[3]);var actual=Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(p[2]),int.Parse(p[1]),HashAlgorithmName.SHA256,expected.Length);return CryptographicOperations.FixedTimeEquals(actual,expected);}catch{return false;}}
}

record AccountWrite(string Username,string? Password,string Role,string? StudentId,bool IsActive=true);
