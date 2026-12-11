namespace TripService.Application.Flights;

public static class FlightBookingUrlValidator
{
    public static bool IsValid(string bookingUrl)
    {
        const string httpsPrefix = "https://";

        if (string.IsNullOrEmpty(bookingUrl) ||
            bookingUrl.Length > 16384 ||
            !bookingUrl.StartsWith(
                httpsPrefix,
                StringComparison.OrdinalIgnoreCase) ||
            bookingUrl.Contains('#') ||
            bookingUrl.Any(c =>
                char.IsWhiteSpace(c) ||
                char.IsControl(c) ||
                c == '\\'))
        {
            return false;
        }

        if (!Uri.TryCreate(
                bookingUrl,
                UriKind.Absolute,
                out var bookingUri))
        {
            return false;
        }

        if (bookingUri.Scheme != Uri.UriSchemeHttps ||
            !bookingUri.IsDefaultPort ||
            !string.IsNullOrEmpty(bookingUri.UserInfo))
        {
            return false;
        }

        if (bookingUri.Host is not (
            "aviasales.ru" or
            "www.aviasales.ru" or
            "aviasales.com" or
            "www.aviasales.com"))
        {
            return false;
        }

        // Получаем исходный путь до нормализации Uri.
        var pathStart = bookingUrl.IndexOfAny(
            new[] { '/', '?' },
            httpsPrefix.Length);

        if (pathStart < 0 ||
            bookingUrl[pathStart] != '/')
        {
            return false;
        }

        var authority = bookingUrl[
            httpsPrefix.Length..pathStart];

        if (!authority.Equals(
                bookingUri.Host,
                StringComparison.OrdinalIgnoreCase) &&
            !authority.Equals(
                bookingUri.Host + ":443",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var queryStart = bookingUrl.IndexOf(
            '?',
            pathStart);

        var decodedPath = queryStart < 0
            ? bookingUrl[pathStart..]
            : bookingUrl[pathStart..queryStart];

        // Три этапа декодирования, как на стороне Python.
        for (var i = 0; i < 3; i++)
        {
            decodedPath = Uri.UnescapeDataString(decodedPath);
        }

        if (!decodedPath.StartsWith(
                "/search/",
                StringComparison.Ordinal) ||
            decodedPath == "/search/" ||
            decodedPath.Split('/').Any(
                segment => segment is "." or "..") ||
            decodedPath.Any(c =>
                char.IsWhiteSpace(c) ||
                char.IsControl(c) ||
                c == '\\'))
        {
            return false;
        }

        return true;
    }
}
