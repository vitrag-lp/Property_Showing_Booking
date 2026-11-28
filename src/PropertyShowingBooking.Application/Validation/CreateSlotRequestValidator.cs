using FluentValidation;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Application.Validation;

public sealed class CreateSlotRequestValidator : AbstractValidator<CreateSlotRequest>
{
    public CreateSlotRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.PropertyId)
            .NotEmpty()
            .MaximumLength(ShowingSlotRules.MaxPropertyIdLength);

        RuleFor(x => x.StartsAt)
            .NotEmpty()
            .Must(startsAt => startsAt.ToUniversalTime() > timeProvider.GetUtcNow())
            .WithMessage("StartsAt must be in the future.");

        RuleFor(x => x.DurationMinutes)
            .InclusiveBetween(ShowingSlotRules.MinDurationMinutes, ShowingSlotRules.MaxDurationMinutes);

        RuleFor(x => x.Capacity)
            .InclusiveBetween(ShowingSlotRules.MinCapacity, ShowingSlotRules.MaxCapacity);
    }
}
