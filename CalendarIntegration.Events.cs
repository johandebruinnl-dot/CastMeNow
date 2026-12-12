using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed partial class CalendarIntegration
{
    private async Task<IReadOnlyList<CalendarAgendaEvent>> LoadEventsAsync(CalendarSource source, string accessToken,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var result = new List<CalendarAgendaEvent>();
        var start = now.ToString("O", CultureInfo.InvariantCulture);
        var end = now.AddDays(2).ToString("O", CultureInfo.InvariantCulture);
        var graph = source.Provider == "microsoft";
        var path = graph
            ? "https://graph.microsoft.com/v1.0/" + (source.CalendarId == "me" ? "me" : "users/" + Uri.EscapeDataString(source.CalendarId)) + "/calendarView"
            : "https://www.googleapis.com/calendar/v3/calendars/" + Uri.EscapeDataString(source.CalendarId) + "/events";
        var values = graph ? new Dictionary<string, string>
        {
            ["startDateTime"] = start, ["endDateTime"] = end,
            ["$select"] = "subject,start,end,isAllDay,isCancelled,sensitivity,showAs,responseStatus",
            ["$top"] = "250", ["$orderby"] = "start/dateTime"
        } : new Dictionary<string, string>
        {
            ["timeMin"] = start, ["timeMax"] = end, ["singleEvents"] = "true", ["orderBy"] = "startTime",
            ["showDeleted"] = "false", ["maxResults"] = "250", ["maxAttendees"] = "1", ["timeZone"] = source.TimeZone,
            ["fields"] = "timeZone,nextPageToken,items(status,summary,visibility,transparency,start,end,attendees(self,responseStatus))"
        };
        var next = path + "?" + Query(values);
        for (var page = 0; page < 8; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, next);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (graph) request.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"UTC\"");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new CalendarProviderException(
                unauthorized: response.StatusCode == HttpStatusCode.Unauthorized,
                forbidden: response.StatusCode == HttpStatusCode.Forbidden);
            using var data = await ReadJsonAsync(response, 2 * 1024 * 1024, cancellationToken);
            var root = data.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new CalendarProviderException();
            var property = graph ? "value" : "items";
            // Google omits items for an empty calendar; Graph requires its value array.
            if (!root.TryGetProperty(property, out var events))
            {
                if (graph) throw new CalendarProviderException();
            }
            else
            {
                if (events.ValueKind != JsonValueKind.Array) throw new CalendarProviderException();
                var calendarZone = Text(root, "timeZone") ?? source.TimeZone;
                foreach (var item in events.EnumerateArray())
                {
                    var parsed = graph ? ParseMicrosoftEvent(item, source) : ParseGoogleEvent(item, source, calendarZone);
                    if (parsed is not null) result.Add(parsed);
                    if (result.Count > 2000) throw new CalendarProviderException();
                }
            }
            if (graph)
            {
                var link = Text(root, "@odata.nextLink");
                if (string.IsNullOrEmpty(link)) return result;
                if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0
                    || uri.Host != "graph.microsoft.com" || uri.Port != 443 || uri.Fragment.Length != 0
                    || !uri.AbsolutePath.Equals(new Uri(path).AbsolutePath, StringComparison.Ordinal)) throw new CalendarProviderException();
                next = uri.AbsoluteUri;
            }
            else
            {
                var token = Text(root, "nextPageToken");
                if (string.IsNullOrEmpty(token)) return result;
                if (token.Length > 8192) throw new CalendarProviderException();
                values["pageToken"] = token;
                next = path + "?" + Query(values);
            }
        }
        // A truncated feed cannot safely assert that a room is available.
        throw new CalendarProviderException();
    }

    internal static CalendarAgendaEvent? ParseMicrosoftEvent(JsonElement item, CalendarSource source)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new CalendarProviderException();
        if (Flag(item, "isCancelled") || item.TryGetProperty("responseStatus", out var response)
            && Text(response, "response") == "declined") return null;
        var start = ParseMicrosoftTime(RequiredObject(item, "start"));
        var end = ParseMicrosoftTime(RequiredObject(item, "end"));
        if (end <= start) throw new CalendarProviderException();
        var showAs = Text(item, "showAs");
        var isPrivate = Text(item, "sensitivity") is "private" or "confidential" || !source.ShowTitles;
        var title = isPrivate ? "Reserved" : SafeTitle(Text(item, "subject"));
        return new CalendarAgendaEvent(title, start, end, Flag(item, "isAllDay"), showAs != "free", isPrivate);
    }

    internal static CalendarAgendaEvent? ParseGoogleEvent(JsonElement item, CalendarSource source, string calendarTimeZone)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new CalendarProviderException();
        if (Text(item, "status") == "cancelled") return null;
        if (item.TryGetProperty("attendees", out var attendees) && attendees.ValueKind == JsonValueKind.Array
            && attendees.EnumerateArray().Any(attendee => Flag(attendee, "self") && Text(attendee, "responseStatus") == "declined")) return null;
        var startData = RequiredObject(item, "start");
        var endData = RequiredObject(item, "end");
        var allDay = Text(startData, "date") is not null;
        if (allDay != (Text(endData, "date") is not null)) throw new CalendarProviderException();
        var start = ParseGoogleTime(startData, calendarTimeZone);
        var end = ParseGoogleTime(endData, calendarTimeZone);
        if (end <= start) throw new CalendarProviderException();
        var isPrivate = Text(item, "visibility") is "private" or "confidential" || !source.ShowTitles;
        return new CalendarAgendaEvent(isPrivate ? "Reserved" : SafeTitle(Text(item, "summary")), start, end, allDay,
            Text(item, "transparency") != "transparent", isPrivate);
    }

    private static DateTimeOffset ParseMicrosoftTime(JsonElement value)
    {
        var dateTime = Text(value, "dateTime") ?? throw new CalendarProviderException();
        return ParseLocalTime(dateTime, Text(value, "timeZone") ?? "UTC");
    }

    private static DateTimeOffset ParseGoogleTime(JsonElement value, string calendarTimeZone)
    {
        if (Text(value, "date") is { } date)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                throw new CalendarProviderException();
            // Google all-day ends are exclusive. Keep that next-midnight instant, including DST changes.
            return ParseLocalTime(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00", calendarTimeZone);
        }
        return ParseLocalTime(Text(value, "dateTime") ?? throw new CalendarProviderException(), Text(value, "timeZone") ?? calendarTimeZone);
    }

    private static DateTimeOffset ParseLocalTime(string value, string zoneId)
    {
        if (value.Length > 100 || !Regex.IsMatch(value, @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})?\z", RegexOptions.IgnoreCase))
            throw new CalendarProviderException();
        if (Regex.IsMatch(value, @"(?:Z|[+-]\d{2}:\d{2})\z", RegexOptions.IgnoreCase)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset)) return offset.ToUniversalTime();
        if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) throw new CalendarProviderException();
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) { throw new CalendarProviderException(); }
        // An ambiguous/missing offset must not invent an availability interval at a DST transition.
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) throw new CalendarProviderException();
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }

    private static JsonElement RequiredObject(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object ? value : throw new CalendarProviderException();
    private static bool Flag(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
    private static string SafeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Reserved";
        return new string(title.Where(character => !char.IsControl(character)).Take(120).ToArray()).Trim() is { Length: > 0 } clean ? clean : "Reserved";
    }
}
