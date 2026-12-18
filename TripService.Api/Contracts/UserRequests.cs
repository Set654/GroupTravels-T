using System.Text.Json.Serialization;

namespace TripService.Api.Contracts;

public sealed class UpdateProfileRequest
{
    private string? _name;
    private string? _email;
    private string? _tbankPaymentUrl;

    [JsonIgnore]
    public bool NameSpecified { get; private set; }
    [JsonIgnore]
    public bool EmailSpecified { get; private set; }
    [JsonIgnore]
    public bool PaymentUrlSpecified { get; private set; }

    public string? Name
    {
        get => _name;
        set { _name = value; NameSpecified = true; }
    }

    public string? Email
    {
        get => _email;
        set { _email = value; EmailSpecified = true; }
    }

    public string? TbankPaymentUrl
    {
        get => _tbankPaymentUrl;
        set { _tbankPaymentUrl = value; PaymentUrlSpecified = true; }
    }

    public bool? IsDarkTheme { get; set; }
}
