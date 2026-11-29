using Microsoft.Extensions.DependencyInjection.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Infrastructure.Repositories;
using VFMS.Infrastructure.Workers;

namespace VFMS.API.Extensions;

/// <summary>DI registrations for feature group 7 (Yoga and Group Class Management).</summary>
public static class YogaModule
{
    public static IServiceCollection AddYogaModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IYogaRepository, YogaRepository>();
        services.AddScoped<IYogaStudioService, YogaStudioService>();
        services.AddScoped<IYogaClassService, YogaClassService>();
        services.AddScoped<IYogaBookingRepository, YogaBookingRepository>();
        services.AddScoped<IYogaBookingService, YogaBookingService>();
        services.AddScoped<IYogaAttendanceService, YogaAttendanceService>();
        services.AddScoped<IYogaClassOpeningRepository, YogaClassOpeningRepository>();
        services.AddScoped<IYogaClassOpeningService, YogaClassOpeningService>();
        services.AddScoped<IYogaClassReviewRepository, YogaClassReviewRepository>();
        services.AddScoped<IYogaClassReviewService, YogaClassReviewService>();
        services.AddSingleton<YogaDeadlineSignal>();
        services.AddSingleton<IYogaDeadlineSignal>(sp => sp.GetRequiredService<YogaDeadlineSignal>());
        services.AddHostedService<YogaClassDeadlineWorker>();   // GBR-81
        return services;
    }
}
