using System.Text;
using System.Text.Json.Serialization;
using AquaErp.Api.Common;
using AquaErp.Application;
using AquaErp.Infrastructure;
using AquaErp.Infrastructure.Persistence;
using AquaErp.Infrastructure.Persistence.Seed;
using AquaErp.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Enums travel as their integer values so the client can compare against the same
        // numbers the database stores, and nulls are dropped to keep payloads small.
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;

        // Audit timestamps are stored in UTC; send them with their zone so browsers east or
        // west of UTC show the right time. See UtcTimestampJson for why only those.
        options.JsonSerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata
            .DefaultJsonTypeInfoResolver { Modifiers = { UtcTimestampJson.Apply } };
    });

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey) || jwtOptions.SigningKey.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be configured with at least 32 characters. " +
        "Set it in appsettings or as the environment variable Jwt__SigningKey.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            // No grace period on expiry; a shift handover should not extend a session.
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();

const string CorsPolicy = "AquaErpClient";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                     ?? ["http://localhost:4200"];

builder.Services.AddCors(options =>
    options.AddPolicy(CorsPolicy, policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "AquaERP API",
        Version = "v1",
        Description = "ERP for a water bottling plant: procurement, inventory, production, sales, payroll and general ledger."
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the access token returned by /api/auth/login."
    });

    // Swashbuckle 10 takes a factory here so the requirement can reference the scheme that
    // was just registered on the document being built.
    options.AddSecurityRequirement(_ => new OpenApiSecurityRequirement
    {
        { new OpenApiSecuritySchemeReference("Bearer"), new List<string>() }
    });
});

var app = builder.Build();

// First in the pipeline so it catches anything thrown further down.
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "AquaERP API v1");
        options.DocumentTitle = "AquaERP API";
    });
}

app.UseCors(CorsPolicy);
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }))
    .AllowAnonymous();

await InitialiseDatabaseAsync(app);

app.Run();

/// <summary>
/// Applies migrations and seeds on startup.
///
/// The seeder is additive, so a new release picks up its new pages, GL slots and numbering rows
/// without an administrator running anything by hand. Seeding is skipped when it is switched
/// off in configuration, which is what a controlled production rollout wants.
/// </summary>
static async Task InitialiseDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        var context = scope.ServiceProvider.GetRequiredService<AquaErpDbContext>();

        if (app.Configuration.GetValue("Database:AutoMigrate", true))
        {
            logger.LogInformation("Applying database migrations.");
            await context.Database.MigrateAsync();
        }

        if (app.Configuration.GetValue("Database:AutoSeed", true))
        {
            var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
            await seeder.SeedAsync();
        }
    }
    catch (Exception ex)
    {
        // Starting with an unmigrated database would fail every request in a confusing way;
        // failing loudly here is clearer.
        logger.LogCritical(ex, "Database initialisation failed. The application cannot start.");
        throw;
    }
}

/// <summary>Exposed so an integration test project can host the API.</summary>
public partial class Program;
