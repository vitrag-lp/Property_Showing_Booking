using FluentValidation;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Application.Validation;

public sealed class ListSlotsQueryValidator : AbstractValidator<ListSlotsQuery>
{
    public ListSlotsQueryValidator()
    {
        RuleFor(x => x.PropertyId)
            .MaximumLength(ShowingSlotRules.MaxPropertyIdLength);

        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .When(x => x.Page.HasValue);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListSlotsQuery.MaxPageSize)
            .When(x => x.PageSize.HasValue);

        RuleFor(x => x)
            .Must(query => !query.From.HasValue || !query.To.HasValue || query.From <= query.To)
            .WithMessage("'from' must be earlier than or equal to 'to'.");
    }
}
