using System.Security.Cryptography;
using System.Text;

namespace TripService.Application.Auth;

public sealed class OtpCodeProtector
{
    private readonly byte[]? _key;

    public OtpCodeProtector(string? keyBase64)
    {
        if (string.IsNullOrWhiteSpace(keyBase64)) return;
        try
        {
            var key = Convert.FromBase64String(keyBase64);
            if (key.Length >= 32) _key = key;
        }
        catch (FormatException) { }
    }

    public bool IsConfigured => _key is not null;

    public byte[] Hash(string phone, string code)
        => HMACSHA256.HashData(_key ?? throw new InvalidOperationException("OTP key is not configured."),
            Encoding.UTF8.GetBytes($"{phone}:{code}"));
}
