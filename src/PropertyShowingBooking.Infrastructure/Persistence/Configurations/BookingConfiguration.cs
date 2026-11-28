using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Infrastructure.Persistence.Configurations;

public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("bookings", table =>
        {
            table.HasCheckConstraint(
                "ck_bookings_party_size",
                "party_size BETWEEN 1 AND 6");
        });

        builder.HasKey(x => x.Id).HasName("pk_bookings");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");

        builder.Property(x => x.SlotId)
            .HasColumnName("slot_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(x => x.RenterEmail)
            .HasColumnName("renter_email")
            .HasMaxLength(EmailNormalizer.MaxEmailLength)
            .IsRequired();

        builder.Property(x => x.NormalizedRenterEmail)
            .HasColumnName("normalized_renter_email")
            .HasMaxLength(EmailNormalizer.MaxEmailLength)
            .IsRequired();

        builder.Property(x => x.PartySize)
            .HasColumnName("party_size")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20)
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

        builder.HasOne<ShowingSlot>()
            .WithMany()
            .HasForeignKey(x => x.SlotId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_bookings_showing_slots_slot_id");

        // Partial unique index: at most one *active* booking per slot and renter.
        // Cancelled/Attended/NoShow rows are outside the filter, so a renter can
        // book the same slot again after cancelling.
        builder.HasIndex(x => new { x.SlotId, x.NormalizedRenterEmail })
            .IsUnique()
            .HasFilter("status = 'Confirmed'")
            .HasDatabaseName("ix_bookings_slot_email_active");

        builder.HasIndex(x => x.SlotId)
            .HasDatabaseName("ix_bookings_slot_id");
    }
}
