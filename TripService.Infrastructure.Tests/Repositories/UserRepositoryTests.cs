using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TripService.Application.Users;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Repositories;
using Xunit;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TripService.Infrastructure;


namespace TripService.Infrastructure.Tests.Repositories;

public class UserRepositoryTests
{
    private static AppDbContext CreateContext(
    SaveChangesInterceptor? interceptor = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<UserRepositoryTests>()
            .Build();

        var connectionString = configuration
            .GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException(
                "Не настроено тестовое подключение TestConnection.");

        var connectionBuilder =
            new NpgsqlConnectionStringBuilder(connectionString);

        if (connectionBuilder.Database != "GroupTravels_Test")
        {
            throw new InvalidOperationException(
                "Тесты разрешены только для GroupTravels_Test.");
        }

        var optionsBuilder =
            new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connectionString);

        if (interceptor is not null)
        {
            optionsBuilder.AddInterceptors(interceptor);
        }

        return new AppDbContext(optionsBuilder.Options);
    }

    private static string GeneratePhone()
    {
        return $"+7888{Random.Shared.Next(1000000, 10000000)}";
    }

    private static async Task<User> CreateUserAsync(
        AppDbContext context)
    {
        var user = new User
        {
            Name = "Иван",
            Phone = GeneratePhone(),
            Email = $"user_{Guid.NewGuid():N}@example.com",
            TbankPaymentUrl = "https://www.tbank.ru/",
            IsDarkTheme = true
        };

        context.Users.Add(user);

        await context.SaveChangesAsync();

        return user;
    }

    [Fact]
    public async Task GetByIdAsync_WhenUserExists_ReturnsProfile()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        var repository = new UserRepository(context);

        var result = await repository.GetByIdAsync(
            user.Id,
            CancellationToken.None);

        Assert.NotNull(result);

        Assert.Equal(user.Id, result.UserId);
        Assert.Equal(user.Name, result.Name);
        Assert.Equal(user.Phone, result.Phone);
        Assert.Equal(user.Email, result.Email);
        Assert.Equal(
            user.TbankPaymentUrl,
            result.TbankPaymentUrl);
        Assert.Equal(
            user.IsDarkTheme,
            result.IsDarkTheme);
    }

    [Fact]
    public async Task GetByIdAsync_WhenUserDoesNotExist_ReturnsNull()
    {
        await using var context = CreateContext();

        var repository = new UserRepository(context);

        var result = await repository.GetByIdAsync(
            -1,
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetByPhoneAsync_WhenUserExists_ReturnsProfile()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        var repository = new UserRepository(context);

        var result = await repository.GetByPhoneAsync(
            user.Phone,
            CancellationToken.None);

        Assert.NotNull(result);

        Assert.Equal(user.Id, result.UserId);
        Assert.Equal(user.Name, result.Name);
        Assert.Equal(user.Phone, result.Phone);
        Assert.Equal(user.Email, result.Email);
        Assert.Equal(
            user.TbankPaymentUrl,
            result.TbankPaymentUrl);
        Assert.Equal(
            user.IsDarkTheme,
            result.IsDarkTheme);
    }

    [Fact]
    public async Task GetByPhoneAsync_WhenUserDoesNotExist_ReturnsNull()
    {
        await using var context = CreateContext();

        string phone;

        do
        {
            phone = GeneratePhone();
        }
        while (await context.Users.AnyAsync(
            u => u.Phone == phone));

        var repository = new UserRepository(context);

        var result = await repository.GetByPhoneAsync(
            phone,
            CancellationToken.None);

        Assert.Null(result);
    }
    [Fact]
    public async Task GetOrCreateAsync_WhenUserDoesNotExist_CreatesUser()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        string phone;

        do
        {
            phone = GeneratePhone();
        }
        while (await context.Users.AnyAsync(
            u => u.Phone == phone));

        var repository = new UserRepository(context);

        var result = await repository.GetOrCreateAsync(
            phone,
            CancellationToken.None);

        Assert.True(result.IsNewUser);
        Assert.True(result.UserId > 0);

        context.ChangeTracker.Clear();

        var user = await context.Users
            .SingleAsync(u => u.Id == result.UserId);

        Assert.Equal("Пользователь", user.Name);
        Assert.Equal(phone, user.Phone);
        Assert.Null(user.Email);
        Assert.Null(user.TbankPaymentUrl);
        Assert.False(user.IsDarkTheme);
    }
    [Fact]
    public async Task GetOrCreateAsync_WhenUserExists_ReturnsExistingUser()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        var repository = new UserRepository(context);

        var result = await repository.GetOrCreateAsync(
            user.Phone,
            CancellationToken.None);

        Assert.False(result.IsNewUser);
        Assert.Equal(user.Id, result.UserId);

        Assert.Equal(
            1,
            await context.Users.CountAsync(
                u => u.Phone == user.Phone));

        context.ChangeTracker.Clear();

        var savedUser = await context.Users
            .SingleAsync(u => u.Id == user.Id);

        Assert.Equal(user.Name, savedUser.Name);
        Assert.Equal(user.Phone, savedUser.Phone);
        Assert.Equal(user.Email, savedUser.Email);
        Assert.Equal(
            user.TbankPaymentUrl,
            savedUser.TbankPaymentUrl);
        Assert.Equal(
            user.IsDarkTheme,
            savedUser.IsDarkTheme);
    }
    [Fact]
    public async Task GetOrCreateAsync_WhenCalledTwice_CreatesOnlyOneUser()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        string phone;

        do
        {
            phone = GeneratePhone();
        }
        while (await context.Users.AnyAsync(
            u => u.Phone == phone));

        var repository = new UserRepository(context);

        var firstResult = await repository.GetOrCreateAsync(
            phone,
            CancellationToken.None);

        var secondResult = await repository.GetOrCreateAsync(
            phone,
            CancellationToken.None);

        Assert.True(firstResult.IsNewUser);
        Assert.False(secondResult.IsNewUser);

        Assert.Equal(
            firstResult.UserId,
            secondResult.UserId);

        var usersCount = await context.Users
            .CountAsync(u => u.Phone == phone);

        Assert.Equal(1, usersCount);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenUserExists_UpdatesProfile()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        var originalId = user.Id;
        var originalPhone = user.Phone;

        var repository = new UserRepository(context);

        var command = new UpdateProfileCommand(
            "Александр",
            $"updated_{Guid.NewGuid():N}@example.com",
            "https://www.tbank.ru/",
            false);

        var result = await repository.UpdateProfileAsync(
            user.Id,
            command,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.Success,
            result.Status);

        Assert.NotNull(result.Profile);

        Assert.Equal(originalId, result.Profile.UserId);
        Assert.Equal(originalPhone, result.Profile.Phone);
        Assert.Equal(command.Name, result.Profile.Name);
        Assert.Equal(command.Email, result.Profile.Email);
        Assert.Equal(
            command.TbankPaymentUrl,
            result.Profile.TbankPaymentUrl);
        Assert.Equal(
            command.IsDarkTheme,
            result.Profile.IsDarkTheme);

        context.ChangeTracker.Clear();

        var savedUser = await context.Users
            .SingleAsync(u => u.Id == originalId);

        Assert.Equal(originalId, savedUser.Id);
        Assert.Equal(originalPhone, savedUser.Phone);
        Assert.Equal(command.Name, savedUser.Name);
        Assert.Equal(command.Email, savedUser.Email);
        Assert.Equal(
            command.TbankPaymentUrl,
            savedUser.TbankPaymentUrl);
        Assert.Equal(
            command.IsDarkTheme,
            savedUser.IsDarkTheme);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenUserDoesNotExist_ReturnsUserNotFound()
    {
        await using var context = CreateContext();

        var repository = new UserRepository(context);

        var command = new UpdateProfileCommand(
            "Александр",
            null,
            null,
            false);

        var result = await repository.UpdateProfileAsync(
            -1,
            command,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.UserNotFound,
            result.Status);

        Assert.Null(result.Profile);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenEmailAlreadyExists_ReturnsConflict()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var firstUser = await CreateUserAsync(context);
        var secondUser = await CreateUserAsync(context);

        var originalName = secondUser.Name;
        var originalEmail = secondUser.Email;
        var originalPhone = secondUser.Phone;
        var originalPaymentUrl = secondUser.TbankPaymentUrl;
        var originalTheme = secondUser.IsDarkTheme;

        var repository = new UserRepository(context);

        var command = new UpdateProfileCommand(
            "Новое имя",
            firstUser.Email,
            "https://www.tbank.ru/pay/",
            false);

        var result = await repository.UpdateProfileAsync(
            secondUser.Id,
            command,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.EmailAlreadyExists,
            result.Status);

        Assert.Null(result.Profile);

        context.ChangeTracker.Clear();

        var savedUser = await context.Users
            .SingleAsync(u => u.Id == secondUser.Id);

        Assert.Equal(originalName, savedUser.Name);
        Assert.Equal(originalEmail, savedUser.Email);
        Assert.Equal(originalPhone, savedUser.Phone);
        Assert.Equal(originalPaymentUrl, savedUser.TbankPaymentUrl);
        Assert.Equal(originalTheme, savedUser.IsDarkTheme);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenEmailBelongsToSameUser_ReturnsSuccess()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        var originalEmail = user.Email;

        var repository = new UserRepository(context);

        var command = new UpdateProfileCommand(
            "Новое имя",
            originalEmail,
            "https://www.tbank.ru/pay/",
            false);

        var result = await repository.UpdateProfileAsync(
            user.Id,
            command,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.Success,
            result.Status);

        Assert.NotNull(result.Profile);

        Assert.Equal(originalEmail, result.Profile.Email);
        Assert.Equal(command.Name, result.Profile.Name);
        Assert.Equal(
            command.TbankPaymentUrl,
            result.Profile.TbankPaymentUrl);
        Assert.False(result.Profile.IsDarkTheme);

        context.ChangeTracker.Clear();

        var savedUser = await context.Users
            .SingleAsync(u => u.Id == user.Id);

        Assert.Equal(originalEmail, savedUser.Email);
        Assert.Equal(command.Name, savedUser.Name);
        Assert.Equal(
            command.TbankPaymentUrl,
            savedUser.TbankPaymentUrl);
        Assert.False(savedUser.IsDarkTheme);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenOptionalFieldsAreNull_ClearsFields()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var user = await CreateUserAsync(context);

        Assert.NotNull(user.Email);
        Assert.NotNull(user.TbankPaymentUrl);

        var repository = new UserRepository(context);

        var command = new UpdateProfileCommand(
            user.Name,
            null,
            null,
            user.IsDarkTheme);

        var result = await repository.UpdateProfileAsync(
            user.Id,
            command,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.Success,
            result.Status);

        Assert.NotNull(result.Profile);

        Assert.Null(result.Profile.Email);
        Assert.Null(result.Profile.TbankPaymentUrl);

        context.ChangeTracker.Clear();

        var savedUser = await context.Users
            .SingleAsync(u => u.Id == user.Id);

        Assert.Null(savedUser.Email);
        Assert.Null(savedUser.TbankPaymentUrl);

        Assert.Equal(user.Name, savedUser.Name);
        Assert.Equal(user.Phone, savedUser.Phone);
        Assert.Equal(user.IsDarkTheme, savedUser.IsDarkTheme);
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenMultipleUsersHaveNullEmail_ReturnsSuccess()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var firstUser = await CreateUserAsync(context);
        var secondUser = await CreateUserAsync(context);

        var repository = new UserRepository(context);

        var firstCommand = new UpdateProfileCommand(
            firstUser.Name,
            null,
            null,
            false);

        var secondCommand = new UpdateProfileCommand(
            secondUser.Name,
            null,
            null,
            false);

        var firstResult = await repository.UpdateProfileAsync(
            firstUser.Id,
            firstCommand,
            CancellationToken.None);

        var secondResult = await repository.UpdateProfileAsync(
            secondUser.Id,
            secondCommand,
            CancellationToken.None);

        Assert.Equal(
            UpdateProfileStatus.Success,
            firstResult.Status);

        Assert.Equal(
            UpdateProfileStatus.Success,
            secondResult.Status);

        Assert.NotNull(firstResult.Profile);
        Assert.NotNull(secondResult.Profile);

        Assert.Null(firstResult.Profile.Email);
        Assert.Null(secondResult.Profile.Email);

        context.ChangeTracker.Clear();

        var users = await context.Users
            .Where(u => u.Id == firstUser.Id ||
                        u.Id == secondUser.Id)
            .ToListAsync();

        Assert.Equal(2, users.Count);

        Assert.All(users, u =>
        {
            Assert.Null(u.Email);
            Assert.Null(u.TbankPaymentUrl);
        });
    }
    [Fact]
    public async Task GetOrCreateAsync_WhenCalledConcurrently_CreatesOnlyOneUser()
    {
        await using var verificationContext = CreateContext();

        string phone;

        do
        {
            phone = GeneratePhone();
        }
        while (await verificationContext.Users.AnyAsync(
            u => u.Phone == phone));

        var interceptor = new ConcurrentSaveInterceptor();

        using var cts = new CancellationTokenSource(
            TimeSpan.FromSeconds(15));

        async Task<UserRegistrationResult> RegisterAsync()
        {
            await using var context = CreateContext(interceptor);

            var repository = new UserRepository(context);

            return await repository.GetOrCreateAsync(
                phone,
                cts.Token);
        }

        try
        {
            var firstTask = RegisterAsync();
            var secondTask = RegisterAsync();

            var results = await Task.WhenAll(
                firstTask,
                secondTask);

            Assert.Equal(
                results[0].UserId,
                results[1].UserId);
            Assert.Single(results, r => r.IsNewUser);

            Assert.Single(results, r => !r.IsNewUser);

            var users = await verificationContext.Users
                .AsNoTracking()
                .Where(u => u.Phone == phone)
                .ToListAsync();

            var user = Assert.Single(users);

            Assert.Equal(results[0].UserId, user.Id);
            Assert.Equal("Пользователь", user.Name);
            Assert.Null(user.Email);
            Assert.Null(user.TbankPaymentUrl);
            Assert.False(user.IsDarkTheme);
        }
        finally
        {
            await using var cleanupContext = CreateContext();

            await cleanupContext.Users
                .Where(u => u.Phone == phone)
                .ExecuteDeleteAsync();
        }
    }
    private sealed class ConcurrentSaveInterceptor
    : SaveChangesInterceptor
    {
        private int _arrived;

        private readonly TaskCompletionSource<bool> _gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>>
            SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrived) == 2)
            {
                _gate.TrySetResult(true);
            }

            await _gate.Task.WaitAsync(cancellationToken);

            return result;
        }
    }
    [Fact]
    public async Task UpdateProfileAsync_WhenCalledConcurrently_OnlyOneUserGetsEmail()
    {
        int firstUserId;
        int secondUserId;

        string? firstOriginalEmail;
        string? secondOriginalEmail;

        await using (var setupContext = CreateContext())
        {
            await using var transaction =
                await setupContext.Database.BeginTransactionAsync();

            var firstUser = await CreateUserAsync(setupContext);
            var secondUser = await CreateUserAsync(setupContext);

            firstUserId = firstUser.Id;
            secondUserId = secondUser.Id;

            firstOriginalEmail = firstUser.Email;
            secondOriginalEmail = secondUser.Email;

            await transaction.CommitAsync();
        }

        var sharedEmail =
            $"shared_{Guid.NewGuid():N}@example.com";

        var interceptor = new ConcurrentSaveInterceptor();

        using var cts = new CancellationTokenSource(
            TimeSpan.FromSeconds(15));

        async Task<UpdateProfileResult> UpdateAsync(int userId)
        {
            await using var context = CreateContext(interceptor);

            var repository = new UserRepository(context);

            var command = new UpdateProfileCommand(
                "Обновлённое имя",
                sharedEmail,
                null,
                false);

            return await repository.UpdateProfileAsync(
                userId,
                command,
                cts.Token);
        }

        try
        {
            var firstTask = UpdateAsync(firstUserId);
            var secondTask = UpdateAsync(secondUserId);

            var results = await Task.WhenAll(
                firstTask,
                secondTask);

            Assert.Single(
                results,
                r => r.Status == UpdateProfileStatus.Success);

            Assert.Single(
                results,
                r => r.Status == UpdateProfileStatus.EmailAlreadyExists);

            var winnerIndex =
                results[0].Status == UpdateProfileStatus.Success
                    ? 0
                    : 1;

            var loserIndex = 1 - winnerIndex;

            Assert.NotNull(results[winnerIndex].Profile);
            Assert.Equal(
                sharedEmail,
                results[winnerIndex].Profile!.Email);

            Assert.Null(results[loserIndex].Profile);

            await using var verificationContext = CreateContext();

            var users = await verificationContext.Users
                .AsNoTracking()
                .Where(u => u.Id == firstUserId ||
                            u.Id == secondUserId)
                .ToListAsync();

            Assert.Equal(2, users.Count);

            var winner = Assert.Single(
                users,
                u => u.Email == sharedEmail);

            var loser = Assert.Single(
                users,
                u => u.Id != winner.Id);

            var expectedWinnerId = winnerIndex == 0
                ? firstUserId
                : secondUserId;

            var expectedOriginalEmail = loser.Id == firstUserId
                ? firstOriginalEmail
                : secondOriginalEmail;

            Assert.Equal(expectedWinnerId, winner.Id);

            Assert.Equal("Обновлённое имя", winner.Name);
            Assert.Null(winner.TbankPaymentUrl);
            Assert.False(winner.IsDarkTheme);

            Assert.Equal(expectedOriginalEmail, loser.Email);
            Assert.Equal("Иван", loser.Name);
            Assert.Equal(
                "https://www.tbank.ru/",
                loser.TbankPaymentUrl);
            Assert.True(loser.IsDarkTheme);
        }
        finally
        {
            await using var cleanupContext = CreateContext();

            await cleanupContext.Users
                .Where(u => u.Id == firstUserId ||
                            u.Id == secondUserId)
                .ExecuteDeleteAsync();
        }
    }
    [Fact]
    public void AddPersistence_RegistersUserRepository()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<UserRepositoryTests>()
            .Build();

        var connectionString = configuration
            .GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException(
                "Не настроено тестовое подключение TestConnection.");

        var connectionBuilder =
            new NpgsqlConnectionStringBuilder(connectionString);

        if (connectionBuilder.Database != "GroupTravels_Test")
        {
            throw new InvalidOperationException(
                "Тесты разрешены только для GroupTravels_Test.");
        }

        var testConfiguration = new ConfigurationBuilder()
            .AddConfiguration(configuration)
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] =
                        connectionString
                })
            .Build();

        var services = new ServiceCollection();

        services.AddPersistence(testConfiguration);

        using var provider = services.BuildServiceProvider();

        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var firstRepository = firstScope.ServiceProvider
            .GetRequiredService<IUserRepository>();

        var sameScopeRepository = firstScope.ServiceProvider
            .GetRequiredService<IUserRepository>();

        var secondRepository = secondScope.ServiceProvider
            .GetRequiredService<IUserRepository>();

        Assert.IsType<UserRepository>(firstRepository);

        Assert.Same(firstRepository, sameScopeRepository);

        Assert.NotSame(firstRepository, secondRepository);
    }
}