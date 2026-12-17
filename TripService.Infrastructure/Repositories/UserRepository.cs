using Microsoft.EntityFrameworkCore;
using Npgsql;
using TripService.Application.Users;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;

namespace TripService.Infrastructure.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly AppDbContext _context;

    public UserRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<UserProfile?> GetByIdAsync(
        int userId,
        CancellationToken ct)
    {
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserProfile(
                u.Id,
                u.Name,
                u.Phone,
                u.Email,
                u.TbankPaymentUrl,
                u.IsDarkTheme))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<UserProfile?> GetByPhoneAsync(
        string phone,
        CancellationToken ct)
    {
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.Phone == phone)
            .Select(u => new UserProfile(
                u.Id,
                u.Name,
                u.Phone,
                u.Email,
                u.TbankPaymentUrl,
                u.IsDarkTheme))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<UserRegistrationResult> GetOrCreateAsync(
        string phone,
        CancellationToken ct)
    {
        var existingUser = await GetByPhoneAsync(phone, ct);

        if (existingUser is not null)
        {
            return new UserRegistrationResult(
                existingUser.UserId,
                false);
        }

        var user = new User
        {
            Name = "Пользователь",
            Phone = phone,
            Email = null,
            TbankPaymentUrl = null,
            IsDarkTheme = false
        };

        _context.Users.Add(user);

        try
        {
            await _context.SaveChangesAsync(ct);

            return new UserRegistrationResult(
                user.Id,
                true);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException pgException &&
                  pgException.SqlState == PostgresErrorCodes.UniqueViolation &&
                  pgException.ConstraintName == "IX_users_phone")
        {
            _context.Entry(user).State = EntityState.Detached;

            var concurrentUser = await GetByPhoneAsync(phone, ct);

            if (concurrentUser is null)
            {
                throw;
            }

            return new UserRegistrationResult(
                concurrentUser.UserId,
                false);
        }
    }

    public async Task<UpdateProfileResult> UpdateProfileAsync(
        int userId,
        UpdateProfileCommand command,
        CancellationToken ct)
    {
        var user = await _context.Users
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return new UpdateProfileResult(
                UpdateProfileStatus.UserNotFound);
        }

        if (command.NameSpecified)
            user.Name = command.Name;
        user.Email = command.Email;
        user.TbankPaymentUrl = command.TbankPaymentUrl;
        user.IsDarkTheme = command.IsDarkTheme;

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException pgException &&
                  pgException.SqlState == PostgresErrorCodes.UniqueViolation &&
                  pgException.ConstraintName == "IX_users_email")
        {
            _context.Entry(user).State = EntityState.Detached;

            return new UpdateProfileResult(
                UpdateProfileStatus.EmailAlreadyExists);
        }
        catch (DbUpdateConcurrencyException)
        {
            _context.Entry(user).State = EntityState.Detached;

            return new UpdateProfileResult(
                UpdateProfileStatus.UserNotFound);
        }

        var profile = new UserProfile(
            user.Id,
            user.Name,
            user.Phone,
            user.Email,
            user.TbankPaymentUrl,
            user.IsDarkTheme);

        return new UpdateProfileResult(
            UpdateProfileStatus.Success,
            profile);
    }
}
