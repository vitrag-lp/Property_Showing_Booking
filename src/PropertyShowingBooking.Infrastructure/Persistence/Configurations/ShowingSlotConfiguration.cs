using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Infrastructure.Persistence.Configurations;

public sealed class ShowingSlotConfiguration : IEntityTypeConfiguration<ShowingSlot>
{
    public void Configure(EntityTypeBuilder<ShowingSlot> builder)
    {
        builder.ToTable("showing_slots", table =>
        {
            table.HasCheckConstraint(
                "ck_showing_slots_duration_minutes",
                "duration_minutes BETWEEN 15 AND 120");
            table.HasCheckConstraint(
                "ck_showing_slots_capacity",
                "capacity BETWEEN 1 AND 20");
            table.HasCheckConstraint(
                "ck_showing_slots_booked_seats",
                "booked_seats >= 0 AND booked_seats <= capacity");
        });

        builder.HasKey(x => x.Id).HasName("pk_showing_slots");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");

        builder.Property(x => x.PropertyId)
            .HasColumnName("property_id")
            .HasMaxLength(ShowingSlotRules.MaxPropertyIdLength)
            .IsRequired();

        builder.Property(x => x.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(x => x.DurationMinutes)
            .HasColumnName("duration_minutes")
            .IsRequired();

        builder.Property(x => x.Capacity)
            .HasColumnName("capacity")
            .IsRequired();

        builder.Property(x => x.BookedSeats)
            .HasColumnName("booked_seats")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamptz")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Ignore(x => x.SeatsRemaining);

        builder.HasIndex(x => new { x.PropertyId, x.StartsAt })
            .HasDatabaseName("ix_showing_slots_property_id_starts_at");
    }
}
