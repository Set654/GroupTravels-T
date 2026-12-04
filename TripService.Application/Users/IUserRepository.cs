namespace TripService.Application.Users;

public interface IUserRepository
{
    Task<UserProfile?> GetByIdAsync(
        int userId,
        CancellationToken ct);

    Task<UserProfile?> GetByPhoneAsync(
        string phone,
        CancellationToken ct);

    Task<UserRegistrationResult> GetOrCreateAsync(
        string phone,
        CancellationToken ct);

    Task<UpdateProfileResult> UpdateProfileAsync(
        int userId,
        UpdateProfileCommand command,
        CancellationToken ct);
}