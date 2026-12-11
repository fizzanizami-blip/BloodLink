using System.Threading.RateLimiting;
using System.Text.Json.Serialization;
using BloodLink.Api.Core;
using BloodLink.Api.Authentication;
using BloodLink.Domain.Identity;
using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.SignalR;

const string provisionAdmin = "--provision-admin";
var provisioning = args.Contains(provisionAdmin, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != provisionAdmin).ToArray());
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var jwt = new JwtTokens(builder.Configuration["Jwt:SigningKey"]);

builder.Services.AddDbContext<BloodLinkDbContext>(options => options
    .UseSqlServer(connectionString, sql => sql.UseNetTopologySuite())
    .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.SaveChangesFailed)));
builder.Services.AddScoped<SqlServerReadinessCheck>();
builder.Services.AddSingleton(jwt);
builder.Services.AddScoped<Matching>();
builder.Services.AddHttpClient<GeminiGuidance>(client =>
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/"));
builder.Services.AddSignalR();
builder.Services.AddSingleton<IUserIdProvider, NotificationUserIdProvider>();
builder.Services.AddHostedService<NotificationDispatcher>();
builder.Services.AddHostedService<RequestExpiryWorker>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<RequestUrgency>(allowIntegerValues: false)));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<BloodLinkDbContext>();
            if (!long.TryParse(context.Principal?.FindFirst("sub")?.Value, out var id) ||
                !await db.Users.AnyAsync(user => user.Id == id && !user.IsSuspended, context.HttpContext.RequestAborted))
            {
                context.Fail("Account is unavailable.");
            }
        }
    };
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = JwtTokens.Issuer,
        ValidateAudience = true,
        ValidAudience = JwtTokens.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = jwt.SigningKey,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        RoleClaimType = "role"
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Donor", policy => policy.RequireRole("Donor"))
    .AddPolicy("Requester", policy => policy.RequireRole("Requester"))
    .AddPolicy("Admin", policy => policy.RequireRole("Admin"));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("guidance", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 12,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();
if (app.Environment.IsDevelopment())
    await DevelopmentSeed.RunAsync(app.Services, app.Lifetime.ApplicationStopping);
if (provisioning)
{
    await AdminProvisioning.RunAsync(app.Services, app.Lifetime.ApplicationStopping);
    Console.WriteLine($"System administrator is ready: {AdminProvisioning.Email}");
    return;
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => "Hello World!");
app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy" }));
app.MapGet("/health/ready", async (SqlServerReadinessCheck readiness, CancellationToken cancellationToken) =>
{
    if (await readiness.IsReadyAsync(cancellationToken))
    {
        return Results.Ok(new { status = "Healthy" });
    }

    return Results.Json(new { status = "Unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});
app.MapBloodLinkAuthentication();
app.MapCoreEndpoints();

app.Run();
