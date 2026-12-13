using TripService.Api.Extensions;
using TripService.Application.Trips;
using TripService.Infrastructure;
using TripService.Application.Logs;
using TripService.Application.Expenses;
using TripService.Application.Flights;
using TripService.Application.Activities;
using TripService.Application.Auth;
using TripService.Application.Auth.Interfaces;
using TripService.Application.Users;
using TripService.Api.Authentication;
using TripService.Infrastructure.Authentication;
using TripService.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPersistence(builder.Configuration);

builder.Services.AddControllers();

builder.Services.AddScoped<TripQueryService>();
builder.Services.AddScoped<CreateTripService>();
builder.Services.AddScoped<TripMemberService>();
builder.Services.AddScoped<TripLogService>();
builder.Services.AddScoped<FlightSearchService>();
builder.Services.AddScoped<ExpenseService>();
builder.Services.AddScoped<BalanceService>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<SettlementService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(new OtpCodeProtector(
    builder.Configuration["Otp:HmacKeyBase64"]));
var smsRu = builder.Configuration.GetSection(SmsRuOptions.SectionName);
if (string.IsNullOrWhiteSpace(smsRu[nameof(SmsRuOptions.ApiId)]))
{
    builder.Services.AddScoped<ISmsSender, LocalDevelopmentSmsSender>();
}
else
{
    builder.Services.Configure<SmsRuOptions>(smsRu);
    builder.Services.AddHttpClient<ISmsSender, SmsRuSender>(client =>
            client.Timeout = TimeSpan.FromSeconds(10))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        .RemoveAllLoggers();
}

builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();