using System.Text.Json.Serialization;

namespace Riflo.Api.Models;

public class User
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    [JsonIgnore] public string UserNameNormalized { get; set; } = "";
    [JsonIgnore] public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = Roles.Pilgrim;
    public string Lang { get; set; } = "ar";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    [JsonIgnore] public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    [JsonIgnore] public int FailedLogins { get; set; }
    [JsonIgnore] public DateTime? LockoutEnd { get; set; }
    public Agency? Agency { get; set; }
}
