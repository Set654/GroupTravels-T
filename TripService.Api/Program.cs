using TripService.Api.Extensions;
using TripService.Api.OpenApi;
using TripService.Application.Trips;
using TripService.Infrastructure;
using TripService.Application.Logs;
using TripService.Application.Expenses;
using TripService.Application.Flights;
using TripService.Application.Places;
using TripService.Application.Receipts;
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
builder.Services.AddScoped<PlacesService>(sp => new PlacesService(
    sp.GetRequiredService<ITripRepository>(), () => sp.GetRequiredService<IPlacesClient>()));
builder.Services.AddScoped<ExpenseService>();
builder.Services.AddScoped<ReceiptRecognitionService>();
builder.Services.AddScoped<BalanceService>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<SettlementService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(new OtpCodeProtector(
    builder.Configuration["Otp:HmacKeyBase64"]));
var smsPilot = builder.Configuration.GetSection(SmsPilotOptions.SectionName);
var smsRu = builder.Configuration.GetSection(SmsRuOptions.SectionName);
IHttpClientBuilder? smsClient = null;
if (!string.IsNullOrWhiteSpace(smsPilot[nameof(SmsPilotOptions.ApiKey)]))
{
    builder.Services.Configure<SmsPilotOptions>(smsPilot);
    smsClient = builder.Services.AddHttpClient<ISmsSender, SmsPilotSender>();
}
else if (!string.IsNullOrWhiteSpace(smsRu[nameof(SmsRuOptions.ApiId)]))
{
    builder.Services.Configure<SmsRuOptions>(smsRu);
    smsClient = builder.Services.AddHttpClient<ISmsSender, SmsRuSender>();
}
else
{
    builder.Services.AddScoped<ISmsSender, LocalDevelopmentSmsSender>();
}

smsClient?.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    .RemoveAllLoggers();

builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddOpenApi(options => options.AddOperationTransformer<ExpenseMultipartOperationTransformer>());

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