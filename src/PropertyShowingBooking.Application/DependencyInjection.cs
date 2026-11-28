using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PropertyShowingBooking.Application.Services;
using PropertyShowingBooking.Application.Validation;

namespace PropertyShowingBooking.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<CreateSlotRequestValidator>(ServiceLifetime.Scoped);

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<ISlotService, SlotService>();
        services.AddScoped<IBookingService, BookingService>();

        return services;
    }
}
