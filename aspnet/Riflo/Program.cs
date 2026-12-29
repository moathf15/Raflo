using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Riflo.Api.Data;
using Riflo.Api.Services;
using Riflo.Services;

var builder = WebApplication.CreateBuilder(args);

// ===================== Database =====================
// the connection string is in appsettings.json (ConnectionStrings:DefaultConnection); see README-Visual-Studio.txt
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing from appsettings.json.");
}
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3)));

// ===================== Services =====================
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Texts>();
builder.Services.AddScoped<RequestText>();
builder.Services.AddScoped<CatalogueService>();
builder.Services.AddScoped<PlanService>();
builder.Services.AddScoped<ILicenseVerifier, RegistryLicenseVerifier>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<RifloApi>();

// the MVC pages (forms) need the antiforgery token; the API answers JSON to the site and to other clients
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()))
    .AddJsonOptions(options => ApiJson.Apply(options.JsonSerializerOptions));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Riflo API", Version = "v1" });
    options.CustomSchemaIds(type => type.FullName);
    // only the API (api/...): the site's pages are not part of it
    options.DocInclusionPredicate((_, api) => api.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true);
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Description = "POST api/Auth/Login, then paste the token here"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }, Array.Empty<string>() }
    });
});

// keep the login / antiforgery keys when the site restarts (otherwise everyone is signed out)
string appData = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
builder.Services.AddDataProtection()
    .SetApplicationName("Riflo")
    .PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keys ? keys : Path.Combine(appData, "keys")));

// ===================== Login: cookie for the site, JWT for the API =====================
// Jwt:Key signs the login tokens. When it is not set, a random key is made once and kept in App_Data/keys/jwt.key.
string jwtKey = builder.Configuration["Jwt:Key"] is { Length: >= 32 } configuredKey ? configuredKey : TokenService.LocalKey(Path.Combine(appData, "keys"));
if (jwtKey.Contains("REPLACE", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("Jwt:Key must be a secret random text of at least 32 characters.");
}
builder.Services.Configure<TokenOptions>(o =>
{
    o.Key = jwtKey;
    o.Issuer = builder.Configuration["Jwt:Issuer"] ?? "Riflo";
    o.Audience = builder.Configuration["Jwt:Audience"] ?? "Riflo";
});

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = "Smart";
    options.DefaultChallengeScheme = "Smart";
    options.DefaultForbidScheme = "Smart";
})
.AddPolicyScheme("Smart", "Cookie for the site, JWT for the API", options =>
{
    // the API (/api/...) only accepts a JWT in the Authorization header; the site's cookie is never used there,
    // so another website can not make the visitor's browser call the API
    // a guest (no account) is known by the key in the X-Riflo-Guest header, and only when no JWT is sent
    options.ForwardDefaultSelector = context => !context.Request.Path.StartsWithSegments("/api")
        ? CookieAuthenticationDefaults.AuthenticationScheme
        : context.Request.Headers.Authorization.Count == 0 && context.Request.Headers.ContainsKey(GuestAccess.Header)
            ? GuestAccess.Scheme
            : JwtBearerDefaults.AuthenticationScheme;
})
.AddScheme<AuthenticationSchemeOptions, GuestAuthHandler>(GuestAccess.Scheme, null)
.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
{
    options.Cookie.Name = "riflo.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.LoginPath = "/account/login";
    options.LogoutPath = "/account/logout";
    options.AccessDeniedPath = "/account/denied";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = false;
    // the cookie keeps the API token; a token that the API no longer accepts (signed out elsewhere,
    // password changed, account stopped) signs the visitor out of the site on the next page
    options.Events.OnValidatePrincipal = async context =>
    {
        string? id = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        string? stamp = context.Principal?.FindFirst(TokenService.StampClaim)?.Value;
        ApplicationDbContext db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
        bool ok = int.TryParse(id, out int userId) && stamp != null &&
                  await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.SecurityStamp == stamp);
        if (!ok)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
})
.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "Riflo",
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"] ?? "Riflo",
        ValidateLifetime = true, ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        NameClaimType = ClaimTypes.Name, RoleClaimType = ClaimTypes.Role
    };
    // the "stamp" inside the token must still match the user's row: sign-out, a new password
    // or a stopped account make every older token useless at once
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            string? id = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            string? stamp = context.Principal?.FindFirst(TokenService.StampClaim)?.Value;
            string? role = context.Principal?.FindFirst(ClaimTypes.Role)?.Value;
            ApplicationDbContext db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
            bool ok = int.TryParse(id, out int userId) && stamp != null &&
                      await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.SecurityStamp == stamp && u.Role == role);
            if (!ok) context.Fail("Token was revoked.");
        }
    };
});
builder.Services.AddAuthorization();

// ===================== Limits per visitor (IP address) =====================
// The site calls its own API from the server, so those calls all come from the server's address.
// They carry a secret header and are not limited here (the limit is applied on the site's pages instead).
string internalCallKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("riflo-internal:" + jwtKey)));
builder.Services.AddSingleton(new InternalCall(internalCallKey));
RateLimitPartition<string> Window(HttpContext c, int limit, TimeSpan window)
{
    if (c.Request.Headers[InternalCall.Header] == internalCallKey) return RateLimitPartition.GetNoLimiter("internal");
    return RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window, QueueLimit = 0 });
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // sign in, sign up, join codes: a group on the same hotel Wi-Fi shares one address, so 60 a minute
    options.AddPolicy("auth", c => Window(c, 60, TimeSpan.FromMinutes(1)));
    // live checks while typing (user name, licence)
    options.AddPolicy("lookup", c => Window(c, 240, TimeSpan.FromMinutes(1)));
});

// The site calls the API that is inside this same project: the API address is the address of the running site.
builder.Services.AddHttpClient(RifloApi.ClientName, (serviceProvider, client) =>
{
    HttpRequest? request = serviceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request;
    client.BaseAddress = request != null
        ? new Uri($"{request.Scheme}://{request.Host}{request.PathBase}/")
        : new Uri(builder.Configuration["ApiSettings:BaseUrl"] ?? "http://localhost/");
    client.Timeout = TimeSpan.FromSeconds(60);
    client.DefaultRequestHeaders.Add(InternalCall.Header, internalCallKey);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // on localhost the Visual Studio development certificate is accepted; on the hosting the normal check is used
    ServerCertificateCustomValidationCallback = (message, certificate, chain, errors) =>
        errors == System.Net.Security.SslPolicyErrors.None || message.RequestUri?.IsLoopback == true
});

builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}
app.UseForwardedHeaders();

// security headers for every page
app.Use(async (context, next) =>
{
    var h = context.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    if (!context.Request.Path.StartsWithSegments("/swagger"))
    {
        h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data: https://tile.openstreetmap.org; style-src 'self'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    }
    await next();
});
// friendly error pages for the site (the API keeps its JSON answers)
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"), branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Swagger lists every API. In Development it is open; on the live site only when Swagger:Enabled = true.
if (app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

if (!app.Environment.IsEnvironment("Testing"))
{
    // first run: creates the database and its tables when they are missing (Database:AutoSetup = false turns it off)
    if (app.Configuration.GetValue("Database:AutoSetup", true))
        await DatabaseSetup.EnsureAsync(connectionString, app.Logger);
    await Bootstrap.EnsureAdminAsync(app.Services, app.Configuration, app.Logger);
}

app.Run();

public partial class Program;
