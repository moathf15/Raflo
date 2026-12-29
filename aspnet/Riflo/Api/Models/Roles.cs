namespace Riflo.Api.Models;

public static class Roles
{
    public const string Admin = "Admin", Agency = "Agency", Pilgrim = "Pilgrim";
    /// <summary>A rider without an account, known by the key on their phone (never a stored account role).</summary>
    public const string Guest = "Guest";
}
