using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace PropertyShowingBooking.IntegrationTests;

/// <summary>
/// Boots the real API in-process against a real PostgreSQL database.
///
/// By default a PostgreSQL Testcontainer is started. In sandboxed CI where the
/// Docker socket is unavailable, set TEST_POSTGRES_CONNECTION to an existing
/// PostgreSQL instance; the same migrations and assertions still run.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer? _container;
    private readonly List<string> _environmentVariables = [];
    private string _connectionString = string.Empty;

    public ApiFactory()
    {
        var externalConnectionString = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(externalConnectionString))
        {
            _container = new PostgreSqlBuilder("postgres:17-alpine")
                .WithDatabase("property_showing_tests")
                .WithUsername("psb_test")
                .WithPassword("psb_test_password_123")
                .Build();
        }
        else
        {
            _connectionString = externalConnectionString;
        }
    }

    public async Task InitializeAsync()
    {
        if (_container is not null)
        {
            await _container.StartAsync();
            _connectionString = _container.GetConnectionString();
        }

        SetEnvironmentVariable("ConnectionStrings__Postgres", _connectionString);
        SetEnvironmentVariable("Redis__Enabled", "false");
        SetEnvironmentVariable("Database__AutoMigrate", "true");
        SetEnvironmentVariable("Database__EnableDetailedErrors", "true");
        SetEnvironmentVariable("RateLimiting__Enabled", "false");
        SetEnvironmentVariable("Security__AllowClientActorFallback", "true");
        SetEnvironmentVariable("Swagger__Enabled", "false");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = _connectionString,
                ["Redis:Enabled"] = "false",
                ["Database:AutoMigrate"] = "true",
                ["Database:EnableDetailedErrors"] = "true",
                ["RateLimiting:Enabled"] = "false",
                ["Security:AllowClientActorFallback"] = "true",
                ["Swagger:Enabled"] = "false"
            });
        });
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        foreach (var name in _environmentVariables)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    public async Task<T> WithDbContextAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(dbContext);
    }

    public Task SetSlotStartsAtAsync(Guid slotId, DateTimeOffset startsAt) =>
        WithDbContextAsync(dbContext => dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE showing_slots SET starts_at = {startsAt} WHERE id = {slotId}"));

    public Task<(int Capacity, int BookedSeats)> GetSlotStateAsync(Guid slotId) =>
        WithDbContextAsync(async dbContext =>
        {
            var slot = await dbContext.ShowingSlots
                .AsNoTracking()
                .SingleAsync(s => s.Id == slotId);

            return (slot.Capacity, slot.BookedSeats);
        });

    public Task<(int Count, int Seats)> GetActiveBookingSummaryAsync(Guid slotId) =>
        WithDbContextAsync(async dbContext =>
        {
            var bookings = await dbContext.Bookings
                .AsNoTracking()
                .Where(b => b.SlotId == slotId && b.Status == BookingStatus.Confirmed)
                .Select(b => b.PartySize)
                .ToListAsync();

            return (bookings.Count, bookings.Sum());
        });

    public Task<int> GetBookingCountAsync(Guid slotId) =>
        WithDbContextAsync(dbContext => dbContext.Bookings
            .AsNoTracking()
            .CountAsync(b => b.SlotId == slotId));

    public Task<BookingStatus> GetBookingStatusAsync(Guid bookingId) =>
        WithDbContextAsync(async dbContext =>
        {
            var booking = await dbContext.Bookings
                .AsNoTracking()
                .SingleAsync(b => b.Id == bookingId);

            return booking.Status;
        });

    public Task<int> GetHistoryCountAsync(Guid bookingId) =>
        WithDbContextAsync(dbContext => dbContext.BookingHistory
            .AsNoTracking()
            .CountAsync(h => h.BookingId == bookingId));

    private void SetEnvironmentVariable(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);
        _environmentVariables.Add(name);
    }
}

