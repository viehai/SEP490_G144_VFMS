using Microsoft.Extensions.DependencyInjection.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Infrastructure.Repositories;
using VFMS.Infrastructure.Workers;

namespace VFMS.API.Extensions;

public static class NotificationModule
{
    public static IServiceCollection AddNotificationModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<INotificationRetentionRepository, NotificationRetentionRepository>();
        services.AddScoped<INotificationRetentionService, NotificationRetentionService>();
        services.AddHostedService<NotificationArchiveWorker>();
        return services;
    }
}
