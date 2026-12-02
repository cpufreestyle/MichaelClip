using MichaelClip.Models;

namespace MichaelClip.Models;

// MARK: - History filtering
// Pulled out of SearchWindow so the rules can be tested without a window: the
// search popup applies a text query, a time bucket and a source device, and the
// three have to agree between the "keep existing rows" pass and the "rebuild"
// pass. One pure function is the only way to guarantee that.

public static class PasteFilter
{
    public const int AllTime = 0;
    public const int Today = 1;
    public const int Last7Days = 2;
    public const int Last30Days = 3;

    /// True when `data` survives the text query, the time bucket and the source
    /// filter. `source` null means "all sources" (an empty string is a real
    /// value: pastes captured on this device carry no source name). `now` is
    /// injectable so the time buckets can be tested without the wall clock.
    public static bool Passes(
        PasteData data,
        string? query,
        int timeBucket,
        string? source,
        DateTimeOffset? now = null)
    {
        if (!data.Matches(query ?? "")) return false;

        if (source != null)
        {
            var actual = data.Source ?? "";
            if (!string.Equals(actual, source, StringComparison.OrdinalIgnoreCase)) return false;
        }

        if (timeBucket <= AllTime) return true;

        var when = DateTimeOffset.FromUnixTimeMilliseconds(data.CreateTime).ToLocalTime();
        var reference = (now ?? DateTimeOffset.Now).ToLocalTime();
        var age = reference - when;

        return timeBucket switch
        {
            Today => when.Date == reference.Date,
            Last7Days => age.TotalDays <= 7,
            Last30Days => age.TotalDays <= 30,
            _ => true
        };
    }
}