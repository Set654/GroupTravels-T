using System.Globalization;
using System.Security.Cryptography;
using TripService.Application.Auth.Interfaces;
using TripService.Application.Auth.Models;
using TripService.Application.Users;

namespace TripService.Application.Auth;

public sealed class AuthService
{
    private readonly IOtpChallengeRepository _otp;
    private readonly IUserRepository _users;
    private readonly ISmsSender _sms;
    private readonly OtpCodeProtector _protector;

    public AuthService(IOtpChallengeRepository otp, IUserRepository users,
        ISmsSender sms, OtpCodeProtector protector)
    {
        _otp = otp;
        _users = users;
        _sms = sms;
        _protector = protector;
    }

    public async Task SendCodeAsync(string? inputPhone, string ip, CancellationToken ct)
    {
        var phone = NormalizePhone(inputPhone);
        if (!_protector.IsConfigured || !_sms.IsAvailable) throw Unavailable();
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var reserved = await _otp.TryReserveAsync(new OtpReserveRequest(phone, ip,
            _protector.Hash(phone, code), DateTime.UtcNow), ct);

        if (reserved.Status != OtpReserveStatus.Reserved)
            throw new AuthFailure(429, "OTP_RATE_LIMITED", "Слишком много попыток. Повторите позже.", reserved.RetryAfter);
        var id = reserved.ChallengeId ?? throw new InvalidOperationException("Missing challenge ID.");
        var activated = false;
        try
        {
            if (!await _sms.SendAsync(phone, code, ct)) throw Unavailable();
            var result = await _otp.ActivateAsync(id, DateTime.UtcNow, ct);
            if (result.Status != OtpOperationStatus.Success) throw Unavailable();
            activated = true;
        }
        finally
        {
            if (!activated)
            {
                // Independent bounded token also cleans up a reservation after request cancellation.
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _otp.CancelAsync(id, DateTime.UtcNow, cleanup.Token);
            }
        }
    }

    public async Task<UserRegistrationResult> VerifyCodeAsync(string? inputPhone,
        string? code, CancellationToken ct)
    {
        var phone = NormalizePhone(inputPhone);
        if (code is null || code.Length != 6 || code.Any(c => c < '0' || c > '9'))
            throw InvalidCode();
        if (!_protector.IsConfigured) throw Unavailable();

        var result = await _otp.TryConsumeAsync(phone, _protector.Hash(phone, code), DateTime.UtcNow, ct);
        if (result.Status == OtpConsumeStatus.AttemptsExceeded)
            throw new AuthFailure(429, "OTP_RATE_LIMITED", "Слишком много попыток. Запросите новый код позже.");
        if (result.Status != OtpConsumeStatus.Success) throw InvalidCode();

        return await _users.GetOrCreateAsync(phone, ct);
    }

    private static string NormalizePhone(string? value)
    {
        try { return ContactNormalizer.NormalizePhone(value); }
        catch (ArgumentException)
        {
            throw new AuthFailure(400, "INVALID_PHONE", "Проверьте номер телефона.");
        }
    }

    private static AuthFailure Unavailable() => new(503, "SMS_SERVICE_UNAVAILABLE", "Не удалось отправить или проверить SMS. Попробуйте позже.");
    private static AuthFailure InvalidCode() => new(400, "INVALID_OTP", "Неверный или просроченный код. Запросите новый.");
}

public sealed class AuthFailure : Exception
{
    public int StatusCode { get; }
    public string Code { get; }
    public TimeSpan? RetryAfter { get; }

    public AuthFailure(int statusCode, string code, string message, TimeSpan? retryAfter = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        RetryAfter = retryAfter;
    }
}
