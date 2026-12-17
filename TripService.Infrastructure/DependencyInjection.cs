
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TripService.Application.Activities;
using TripService.Application.Auth.Interfaces;
using TripService.Application.Expenses;
using TripService.Application.Flights.Interfaces;
using TripService.Application.Logs;
using TripService.Application.Places;
using TripService.Application.Receipts;
using TripService.Application.Trips;
using TripService.Application.Users;
using TripService.Infrastructure.Configuration;
using TripService.Infrastructure.Flights;
using TripService.Infrastructure.Options;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Persistence.Repositories;
using TripService.Infrastructure.Places;
using TripService.Infrastructure.Receipts;
using TripService.Infrastructure.Repositories;

namespace TripService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration
            .GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Не настроена строка подключения DefaultConnection.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddScoped<ITripRepository, TripRepository>();

        services.AddScoped<IActivityRepository, ActivityRepository>();

        services.AddScoped<ILogRepository, LogRepository>();

        services.Configure<OtpOptions>(
            configuration.GetSection(OtpOptions.SectionName));

        services.AddScoped<IOtpChallengeRepository, OtpChallengeRepository>();

        services.AddScoped<IExpenseRepository, ExpenseRepository>();
        services.AddSingleton<IReceiptThumbnailGenerator, ReceiptThumbnailGenerator>();

        services.AddScoped<ISettlementRepository, SettlementRepository>();

        services.AddScoped<IUserRepository, UserRepository>();

        services.Configure<PythonFlightSearchOptions>(
            configuration.GetSection(PythonFlightSearchOptions.SectionName));

        services.AddHttpClient<IFlightSearchClient, FlightSearchClient>(
            (serviceProvider, client) =>
            {
                var options = serviceProvider
                    .GetRequiredService<
                        Microsoft.Extensions.Options.IOptions<PythonFlightSearchOptions>>()
                    .Value;

                if (!Uri.TryCreate(
                        options.BaseUrl,
                        UriKind.Absolute,
                        out var baseUri) ||
                    (baseUri.Scheme != Uri.UriSchemeHttp &&
                     baseUri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new InvalidOperationException(
                        "Некорректный PythonFlightSearch:BaseUrl.");
                }

                client.BaseAddress = baseUri;
                client.Timeout = TimeSpan.FromSeconds(
                    options.TimeoutSeconds);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            });

        services.Configure<PythonPlacesOptions>(configuration.GetSection(PythonPlacesOptions.SectionName));
        services.AddHttpClient<IPlacesClient, PlacesClient>((serviceProvider, client) =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<PythonPlacesOptions>>().Value;
                if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var address) ||
                    (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) ||
                    string.IsNullOrEmpty(address.Host) || address.UserInfo.Length != 0 ||
                    address.Query.Length != 0 || address.Fragment.Length != 0)
                {
                    throw new InvalidOperationException("Некорректный PythonPlaces:BaseUrl.");
                }

                if (options.TimeoutSeconds <= 0)
                    throw new InvalidOperationException("PythonPlaces:TimeoutSeconds должен быть положительным.");

                client.BaseAddress = address;
                client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RedactLoggedHeaders(new[] { PlacesClient.ApiKeyHeader });

        services.Configure<PythonOcrOptions>(configuration.GetSection(PythonOcrOptions.SectionName));
        services.AddHttpClient<IReceiptRecognitionClient, ReceiptRecognitionClient>(client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.MaxResponseContentBufferSize = 64 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            })
            .RedactLoggedHeaders(new[] { "X-Internal-Api-Key" });

        return services;
    }
}
