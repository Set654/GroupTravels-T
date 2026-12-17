namespace TripService.Application.Users;

public sealed class UserService
{
    private readonly IUserRepository _users;
    public UserService(IUserRepository users) => _users = users;

    public Task<UserProfile?> GetAsync(int userId, CancellationToken ct)
        => _users.GetByIdAsync(userId, ct);

    public async Task<UpdateProfileResult> UpdateAsync(int userId,
        bool nameSpecified, string? name,
        bool emailSpecified, string? email, bool urlSpecified, string? url,
        bool? isDarkTheme, CancellationToken ct)
    {
        var current = await _users.GetByIdAsync(userId, ct);
        if (current is null)
            return new UpdateProfileResult(UpdateProfileStatus.UserNotFound);

        var command = new UpdateProfileCommand(
            nameSpecified ? ValidateName(name) : current.Name,
            emailSpecified ? ContactNormalizer.NormalizeEmail(email) : current.Email,
            urlSpecified ? ValidatePaymentUrl(url) : current.TbankPaymentUrl,
            isDarkTheme ?? current.IsDarkTheme,
            nameSpecified);

        return await _users.UpdateProfileAsync(userId, command, ct);
    }

    private static string ValidateName(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || name.Any(char.IsControl))
            throw new ArgumentException("Введите имя длиной от 1 до 100 символов.");
        return name;
    }

    private static string? ValidatePaymentUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var url = value.Trim();
        if (url.Length > 2048 || url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\') ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Host is not ("tbank.ru" or "www.tbank.ru" or "tinkoff.ru" or "www.tinkoff.ru") ||
            !uri.AbsolutePath.StartsWith("/rm/", StringComparison.Ordinal) || uri.AbsolutePath == "/rm/")
            throw new ArgumentException("Укажите корректную ссылку Т-Банка на перевод.");
        return url;
    }
}
