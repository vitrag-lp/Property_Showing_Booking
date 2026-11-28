using FluentValidation;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Application.Validation;

public sealed class TransitionBookingRequestValidator : AbstractValidator<TransitionBookingRequest>
{
    public TransitionBookingRequestValidator()
    {
        RuleFor(x => x.To)
            .NotEmpty()
            .Must(BeATransitionTarget)
            .WithMessage("'to' must be one of: Cancelled, Attended, NoShow.");

        RuleFor(x => x.Actor)
            .NotEmpty()
            .Must(actor => BookingActorExtensions.TryParse(actor, out _))
            .WithMessage("'actor' must be one of: owner, renter.");

        RuleFor(x => x.Reason)
            .MaximumLength(BookingStateMachine.MaxReasonLength);

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithMessage("Cancellation requires a reason.")
            .When(x => IsCancellation(x.To));
    }

    private static bool BeATransitionTarget(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return Enum.TryParse<BookingStatus>(value.Trim(), ignoreCase: true, out var status)
               && status is BookingStatus.Cancelled or BookingStatus.Attended or BookingStatus.NoShow;
    }

    private static bool IsCancellation(string? value) =>
        string.Equals(value?.Trim(), nameof(BookingStatus.Cancelled), StringComparison.OrdinalIgnoreCase);
}
