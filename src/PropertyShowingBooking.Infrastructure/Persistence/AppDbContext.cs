using Microsoft.EntityFrameworkCore;
using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Domain.Idempotency;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<ShowingSlot> ShowingSlots => Set<ShowingSlot>();

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<BookingHistory> BookingHistory => Set<BookingHistory>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
