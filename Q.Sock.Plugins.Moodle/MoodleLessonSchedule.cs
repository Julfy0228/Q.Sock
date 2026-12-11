using System.Net.Mail;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed record MoodleLessonRequest(
    Guid ActivityId, string? Title, DateOnly Date, TimeOnly Time, string? Timezone,
    int Minutes, string? Repeat, DateOnly? FirstNumerator, DateOnly? RepeatUntil,
    string? ContactEmail, bool Reminder, string[]? Materials);

internal static class MoodleLessonSchedule
{
    internal static DateTime[] Dates(MoodleLessonRequest request, DateTime now)
    {
        if (request.Date == default || request.Minutes is < 15 or > 480)
            throw new ApiException(400, "Проверьте дату и продолжительность занятия.");
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(request.Timezone ?? "UTC"); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ApiException(400, "Выберите корректный часовой пояс.");
        }

        var dates = new List<DateTime>();
        var day = request.Date;
        if (request.Repeat is null or "" or "none")
        {
            dates.Add(Utc(day, request.Time, zone));
        }
        else
        {
            if (request.Repeat is not ("numerator" or "denominator") ||
                request.FirstNumerator is not { } first || request.RepeatUntil is not { } end ||
                end < day || end.DayNumber - day.DayNumber > 364 || Monday(first) > Monday(day))
                throw new ApiException(400, "Проверьте первую неделю и дату завершения серии в пределах года.");
            var denominator = (Monday(day).DayNumber - Monday(first).DayNumber) / 7 % 2 == 1;
            if (denominator != (request.Repeat == "denominator"))
            {
                if (end.DayNumber - day.DayNumber < 7)
                    throw new ApiException(400, "До выбранной даты нет занятий с такой периодичностью.");
                day = day.AddDays(7);
            }
            for (var index = day.DayNumber; index <= end.DayNumber; index += 14)
                dates.Add(Utc(DateOnly.FromDayNumber(index), request.Time, zone));
        }

        if (dates[0] <= now)
            throw new ApiException(400, "Выберите время в будущем.");
        return dates.ToArray();
    }

    internal static string? Contact(string? contact)
    {
        if (string.IsNullOrWhiteSpace(contact))
            return null;
        if (contact.Length <= 254 && MailAddress.TryCreate(contact.Trim(), out var parsed))
            return parsed.Address;
        throw new ApiException(400, "Проверьте адрес электронной почты.");
    }

    internal static string[] Materials(string[]? links)
    {
        if (links is null)
            return [];
        if (links.Length > 20 || links.Any(link => link is null || link.Length > 2000 ||
                !Uri.TryCreate(link, UriKind.Absolute, out var address) || address.Scheme is not ("https" or "http")))
            throw new ApiException(400, "Добавьте до 20 ссылок HTTP или HTTPS.");
        return links.Select(link => link.Trim()).ToArray();
    }

    private static DateOnly Monday(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private static DateTime Utc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time);
        if (zone.IsInvalidTime(local))
            throw new ApiException(400, "Некоторые даты серии попадают в перевод часов. Выберите другое время.");
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
