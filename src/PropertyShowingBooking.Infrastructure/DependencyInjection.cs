using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Infrastructure.Caching;
using PropertyShowingBooking.Infrastructure.Persistence;
using PropertyShowingBooking.Infrastructure.Persistence.Repositories;

namespace PropertyShowingBooking.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
        }

        var commandTimeoutSeconds = configuration.GetValue<int?>("Database:CommandTimeoutSeconds") ?? 30;
        var contextPoolSize = configuration.GetValue<int?>("Database:ContextPoolSize") ?? 512;

        services.AddDbContextPool<AppDbContext>(
            options =>
            {
                options.UseNpgsql(connectionString, npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                });

                options.EnableDetailedErrors(configuration.GetValue<bool>("Database:EnableDetailedErrors"));
                options.EnableSensitiveDataLogging(false);
            },
            poolSize: contextPoolSize);

        services.AddScoped<ISlotRepository, SlotRepository>();
        services.AddScoped<IBookingRepository, BookingRepository>();
        services.AddScoped<IBookingHistoryRepository, BookingHistoryRepository>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        var redisEnabled = configuration.GetValue<bool>("Redis:Enabled");
        if (redisEnabled)
        {
            var redisConnectionString = configuration["Redis:ConnectionString"];
            if (string.IsNullOrWhiteSpace(redisConnectionString))
            {
                throw new InvalidOperationException("Redis:ConnectionString must be configured when Redis is enabled.");
            }

            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                var options = ConfigurationOptions.Parse(redisConnectionString);
                options.AbortOnConnectFail = false;
                options.ConnectRetry = 3;
                options.ConnectTimeout = 5_000;
                return ConnectionMultiplexer.Connect(options);
            });

            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
                options.InstanceName = configuration["Redis:InstanceName"] ?? "psb:";
            });

            services.AddSingleton<ISlotCacheVersionStore, RedisSlotCacheVersionStore>();
        }
        else
        {
            services.AddDistributedMemoryCache();
            services.AddSingleton<ISlotCacheVersionStore, MemorySlotCacheVersionStore>();
        }

        services.AddHybridCache();
        services.Configure<CacheOptions>(configuration.GetSection(CacheOptions.SectionName));
        services.AddSingleton<ISlotReadCache, SlotReadCache>();

        return services;
    }
}
