using FluentValidation;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Application.Validation;

public sealed class CreateBookingRequestValidator : AbstractValidator<CreateBookingRequest>
{
    public CreateBookingRequestValidator()
    {
        RuleFor(x => x.RenterEmail)
            .NotEmpty()
            .MaximumLength(EmailNormalizer.MaxEmailLength)
            .Must(email => EmailNormalizer.TryNormalize(email, out _))
            .WithMessage("RenterEmail must be a valid email address.");

        RuleFor(x => x.PartySize)
            .InclusiveBetween(1, 6);
    }
}
