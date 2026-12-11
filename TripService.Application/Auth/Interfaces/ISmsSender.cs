namespace TripService.Application.Auth.Interfaces;

// A production adapter must return true only when the SMS provider accepts the message.
public interface ISmsSender
{
    bool IsAvailable { get; }
    Task<bool> SendAsync(string phone, string code, CancellationToken ct);
}
