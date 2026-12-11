using System.Net.Mail;

namespace TripService.Application.Users;

public static class ContactNormalizer
{
    public static string NormalizePhone(string? value)
    {
        var phone = new string((value ?? "").Trim()
            .Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '(' or ')'))
            .ToArray());

        if (phone.Length == 11 && phone[0] is '8' or '7')
            phone = "+7" + phone[1..];

        if (phone.Length < 9 || phone.Length > 16 || phone[0] != '+' ||
            phone[1] == '0' || phone.Skip(1).Any(c => c < '0' || c > '9'))
            throw new ArgumentException("Укажите номер в международном формате.");

        return phone;
    }

    public static string? NormalizeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var email = value.Trim().ToLowerInvariant();
        if (email.Length > 150 || email.Any(char.IsWhiteSpace) ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.Ordinal))
            throw new ArgumentException("Некорректный email.");
        return email;
    }
}
