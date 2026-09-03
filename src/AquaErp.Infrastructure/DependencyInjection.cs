using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using AquaErp.Application.Services.Security;
using AquaErp.Infrastructure.Persistence;
using AquaErp.Infrastructure.Persistence.Interceptors;
using AquaErp.Infrastructure.Persistence.Seed;
using AquaErp.Infrastructure.Security;
using AquaErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AquaErp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "No connection string named 'Default' was found in configuration.");

        services.AddScoped<AuditingInterceptor>();

        services.AddDbContext<AquaErpDbContext>((provider, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(AquaErpDbContext).Assembly.FullName);

                // Connection resiliency is deliberately off. Every posting path opens an explicit
                // transaction so stock and the ledger commit together, and EF refuses to combine a
                // retrying execution strategy with user-initiated transactions. Wrapping each one
                // in an execution strategy would work, but a retry replays the whole delegate
                // against a change tracker that already holds the first attempt's modifications,
                // which is a subtle way to double-post. On a LAN to an on-premise SQL Server a
                // dropped connection is rare, and a failed save surfaces a clear error the
                // operator can retry. If this is ever hosted across an unreliable link, move the
                // transactional bodies into IExecutionStrategy.ExecuteAsync and reset the context
                // at the start of each attempt.
                sql.CommandTimeout(60);
            });

            // Document lines have a required navigation to soft-deletable masters such as Item
            // and Supplier, so EF warns that soft-deleting a master would silently drop the
            // lines that reference it from query results. That cannot happen here: every master
            // service refuses to delete a record that has transactions or document references,
            // so a referenced master is only ever deactivated, never soft-deleted. The warning
            // is suppressed rather than left to bury the genuine warnings in startup noise.
            options.ConfigureWarnings(warnings =>
                warnings.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

            options.AddInterceptors(provider.GetRequiredService<AuditingInterceptor>());
        });

        // The application layer only ever sees the interface.
        services.AddScoped<IApplicationDbContext>(provider =>
            provider.GetRequiredService<AquaErpDbContext>());

        services.AddHttpContextAccessor();
        services.AddMemoryCache();

        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IActivityLogger, ActivityLogger>();

        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        services.AddSingleton(jwtOptions);
        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<IAccessTokenIssuer, AccessTokenIssuer>();

        // Core engines. Every document routes through these, so there is exactly one place
        // that writes stock and exactly one that writes the ledger.
        services.AddScoped<IDocumentNumberService, DocumentNumberService>();
        services.AddScoped<IStockPostingService, StockPostingService>();
        services.AddScoped<IGlPostingService, GlPostingService>();
        services.AddScoped<IApprovalService, ApprovalService>();
        services.AddScoped<IPermissionService, PermissionService>();

        services.AddScoped<DatabaseSeeder>();

        return services;
    }
}

/// <summary>Adapts the infrastructure token service to the contract the application layer declares.</summary>
internal sealed class AccessTokenIssuer(ITokenService tokens, JwtOptions options) : IAccessTokenIssuer
{
    public (string Token, DateTime ExpiresOn) CreateAccessToken(Domain.Entities.Security.User user)
        => tokens.CreateAccessToken(user);

    public string CreateRefreshToken() => tokens.CreateRefreshToken();

    public int RefreshTokenDays => options.RefreshTokenDays;
}
