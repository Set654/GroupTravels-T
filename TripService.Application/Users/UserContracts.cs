namespace TripService.Application.Users;

public sealed record UserProfile(
    int UserId,
    string Name,
    string Phone,
    string? Email,
    string? TbankPaymentUrl,
    bool IsDarkTheme);

public sealed record UserRegistrationResult(
    int UserId,
    bool IsNewUser);

public sealed record UpdateProfileCommand(
    string Name,
    string? Email,
    string? TbankPaymentUrl,
    bool IsDarkTheme,
    bool NameSpecified = true);

public enum UpdateProfileStatus
{
    Success,
    UserNotFound,
    EmailAlreadyExists
}

public sealed record UpdateProfileResult(
    UpdateProfileStatus Status,
    UserProfile? Profile = null);
