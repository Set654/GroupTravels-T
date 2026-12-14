using TripService.Application.Places;
using TripService.Application.Trips;

namespace TripService.Application.Tests;

public sealed class PlacesServiceTests
{
    [Fact]
    public async Task DeniedTrip_DoesNotResolveClient()
    {
        var service = new PlacesService(new Trips(false), () => throw new Exception("Unexpected client resolution"));
        Assert.Null(await service.GetCategoriesAsync(1, 2, default));
        Assert.Null(await service.SearchAsync(1, 2, "Paris", null, null, null, null, null, default));
        Assert.Null(await service.ImportAsync(1, 2, "https://en.wikipedia.org/wiki/Paris", default));
        Assert.Null(await service.FindCitiesAsync(1, 2, "Paris", null, default));
    }

    [Fact]
    public async Task InvalidInput_DoesNotResolveClient()
    {
        var service = new PlacesService(new Trips(true), () => throw new Exception("Unexpected client resolution"));
        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => service.SearchAsync(1, 2, "Paris", "fr", null, null, 21, null, default));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("INVALID_PLACE_PARAMETERS", error.ErrorCode);
        await Assert.ThrowsAsync<PlacesServiceException>(() => service.FindCitiesAsync(1, 2, " ", null, default));
    }

    [Fact]
    public async Task MissingConfiguration_ReturnsServiceUnavailable()
    {
        var service = new PlacesService(new Trips(true), () => throw new InvalidOperationException("private configuration"));
        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => service.GetCategoriesAsync(1, 2, default));
        Assert.Equal(503, error.StatusCode);
        Assert.DoesNotContain("private configuration", error.Message);
    }

    private sealed class Trips(bool allowed) : ITripRepository
    {
        public Task<TripAccess?> GetAccessAsync(int userId, int tripId, CancellationToken ct) => Task.FromResult<TripAccess?>(allowed ? new(tripId, 1, "Owner") : null);
        public Task<int> CreateAsync(int userId, string name, DateOnly start, DateOnly end, string? coverUrl, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<TripInfo>> ListAsync(int userId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<TripInfo?> GetAsync(int userId, int tripId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<MemberInfo>> GetMembersAsync(int tripId, CancellationToken ct) => throw new NotSupportedException();
        public Task<MemberInfo> AddVirtualAsync(int userId, int tripId, string virtualName, CancellationToken ct) => throw new NotSupportedException();
        public Task<InviteResult> InviteAsync(int userId, int tripId, string? email, string? phone, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<InvitationInfo>> GetInvitationsAsync(int userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RespondInvitationStatus> RespondToInviteAsync(int userId, int tripId, int memberId, string status, CancellationToken ct) => throw new NotSupportedException();
    }
}
