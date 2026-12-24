using System.Globalization;

namespace TicketRadar.Worker.Bot;

/// <summary>Reads dates, time ranges and prices typed by users.</summary>
public static class InputParser
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>Accepts 31.12.2026, 31.12 (the next such date) and 2026-12-31.</summary>
    public static DateOnly? Date(string text, DateOnly today)
    {
        text = text.Trim();
        if (DateOnly.TryParseExact(text, ["d.M.yyyy", "yyyy-MM-dd"], Culture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        // Only day and month: this year, or next year if that day has passed.
        foreach (var year in new[] { today.Year, today.Year + 1 })
        {
            if (DateOnly.TryParseExact($"{text}.{year}", "d.M.yyyy", Culture, DateTimeStyles.None, out date) && date >= today)
            {
                return date;
            }
        }

        return null;
    }

    /// <summary>Accepts 06:00-12:00, with the start not later than the end.</summary>
    public static (TimeOnly From, TimeOnly To)? TimeRange(string text)
    {
        var parts = text.Split(['-', '–', '—'], StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && TimeOnly.TryParseExact(parts[0], "H:mm", Culture, DateTimeStyles.None, out var from)
            && TimeOnly.TryParseExact(parts[1], "H:mm", Culture, DateTimeStyles.None, out var to)
            && from <= to
                ? (from, to)
                : null;
    }

    /// <summary>Accepts whole soums, with optional separators: 250000, 250 000, 250.000.</summary>
    public static decimal? Price(string text)
    {
        var digits = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or ',')));
        return digits.Length is > 0 and <= 12 && digits.All(char.IsAsciiDigit) && decimal.Parse(digits, Culture) is > 0 and var price
            ? price
            : null;
    }
}
