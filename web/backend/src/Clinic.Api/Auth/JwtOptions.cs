namespace Clinic.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "clinic-web";
    public string Audience { get; set; } = "clinic-web-client";
    public string IssuerSigningKey { get; set; } = string.Empty;
    public int ExpireMinutes { get; set; } = 480;
}