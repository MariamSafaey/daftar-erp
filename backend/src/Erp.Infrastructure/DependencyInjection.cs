using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Infrastructure.BackgroundJobs;
using Erp.Infrastructure.Caching;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Messaging;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Persistence.Repositories;
using Hangfire;
using Hangfire.InMemory;
using Hangfire.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RedisOptions>(configuration.GetSection(RedisOptions.SectionName));
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));

        var database = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var connectionString = configuration.GetConnectionString("Default");

        services.AddDbContext<AppDbContext>(options =>
        {
            // Soft-deleted roles and permissions are filtered on purpose; the join rows are never
            // queried on their own, so EF's required-navigation warning does not apply here.
            options.ConfigureWarnings(w => w.Ignore(
                CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

            if (string.Equals(database.Provider, "InMemory", StringComparison.OrdinalIgnoreCase))
            {
                options.UseInMemoryDatabase(database.InMemoryName ?? "erp-dev");
                return;
            }

            options.UseSqlServer(connectionString, sql =>
            {
                sql.EnableRetryOnFailure(3);
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            });
        });


        var hangfire = configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>() ?? new HangfireOptions();
        var usesInMemory = string.Equals(database.Provider, "InMemory", StringComparison.OrdinalIgnoreCase);

        if (hangfire.Enabled)
        {
            services.AddHangfire(config =>
            {
                config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                    .UseSimpleAssemblyNameTypeSerializer()
                    .UseRecommendedSerializerSettings();

                // In development the API runs on the in-memory provider, so Hangfire keeps its
                // queues in memory too; anywhere else it uses the SQL Server database.
                if (usesInMemory)
                    config.UseInMemoryStorage();
                else
                    config.UseSqlServerStorage(connectionString, new SqlServerStorageOptions
                    {
                        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
                        SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
                        QueuePollInterval = TimeSpan.Zero,
                        UseRecommendedIsolationLevel = true,
                        DisableGlobalLocks = true
                    });
            });

            services.AddHangfireServer(options => options.WorkerCount = hangfire.WorkerCount);
        }

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IProcessedEventStore, ProcessedEventStore>();
        services.AddScoped<IPasswordHasher, PasswordHasher>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IIdentityReadService, IdentityReadService>();
        services.AddScoped<IOrderNumberGenerator, OrderNumberGenerator>();

        // ---- optional infrastructure -------------------------------------------------------
        // Redis and RabbitMQ are an optimisation, not a requirement. When neither is configured the API
        // runs on SQL Server alone: a cache in process memory and an event dispatcher in the same process,
        // both behind the same interfaces, so no service code knows the difference. Configure either and
        // the real one is used instead.
        var redis = configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>() ?? new RedisOptions();
        var rabbit = configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new RabbitMqOptions();

        var useRedis = redis.Enabled && !string.IsNullOrWhiteSpace(redis.ConnectionString);
        var useRabbitMq = rabbit.Enabled && !string.IsNullOrWhiteSpace(rabbit.HostName);

        services.AddMemoryCache();

        if (useRedis)
        {
            services.AddSingleton<ICacheService, RedisCacheService>();
        }
        else
        {
            services.AddSingleton<ICacheService, InMemoryCacheService>();
        }

        if (useRabbitMq)
        {
            services.AddSingleton<IMessageBus, RabbitMqMessageBus>();
            services.AddHostedService<RabbitMqConsumerService>();
        }
        else
        {
            services.AddSingleton<InProcessMessageBus>();
            services.AddSingleton<IMessageBus>(sp => sp.GetRequiredService<InProcessMessageBus>());
            services.AddHostedService<InProcessEventDispatcher>();
        }

        return services;
    }
}
