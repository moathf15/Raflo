namespace Riflo.Api.Models;

public class LicensedCompany
{
    public int Id { get; set; }
    public string LicenseNumber { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string? NameEn { get; set; }
    public string Kind { get; set; } = "umrah";
    public string? Source { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}
