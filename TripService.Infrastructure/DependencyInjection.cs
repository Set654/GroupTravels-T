using TripService.Application.Logs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripService.Application.Auth.Interfaces;
using TripService.Application.Expenses;
using TripService.Application.Trips;
using TripService.Infrastructure.Options;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Persistence.Repositories;
using TripService.Infrastructure.Repositories;
using TripService.Application.Users;

namespace TripService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Не настроена строка подключения DefaultConnection.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddScoped<ITripRepository, TripRepository>();
        services.AddScoped<ILogRepository, LogRepository>();

        services.Configure<OtpOptions>(
            configuration.GetSection(OtpOptions.SectionName));

        services.AddScoped<IOtpChallengeRepository, OtpChallengeRepository>();

        services.AddScoped<IExpenseRepository, ExpenseRepository>();

        services.AddScoped<IUserRepository, UserRepository>();

        return services;
    }
}