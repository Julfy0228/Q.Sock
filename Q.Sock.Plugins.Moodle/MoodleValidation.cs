using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal static class MoodleValidation
{
    internal static bool ValidSite(string? site) =>
        site is { Length: > 0 and <= 64 } && char.IsAsciiLetterOrDigit(site[0])
        && site.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');

    internal static void CheckSite(string? site, MoodleOptions options)
    {
        if (!string.Equals(site, options.SiteId, StringComparison.Ordinal))
            throw new ApiException(403, "Этот сайт Moodle не подключён.");
    }

    internal static string Id(string? id) =>
        id is { Length: > 0 and <= 19 } && id[0] != '0' && id.All(char.IsAsciiDigit)
            ? id : throw new ApiException(400, "Некорректный идентификатор Moodle.");

    internal static string Name(string? value, int maxLength) =>
        TrimTo(value, maxLength) is { Length: > 0 } name
            ? name : throw new ApiException(400, "Название Moodle обязательно.");

    internal static string TrimTo(string? value, int maxLength)
    {
        var text = value?.Trim() ?? "";
        if (text.Length <= maxLength)
            return text;
        return text[..(char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength)].TrimEnd();
    }
}
