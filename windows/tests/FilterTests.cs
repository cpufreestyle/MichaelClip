using MichaelClip.Models;

// Covers the history filter rules used by the search popup: text query, time
// bucket, source device. These used to live inside the WPF window, where they
// could not be exercised without clicking — and where the "keep" pass and the
// rebuild pass could silently disagree.

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(8));

PasteData Make(string text, string source, double hoursAgo)
{
    var when = now.AddHours(-hoursAgo).ToUnixTimeMilliseconds();
    return new PasteData
    {
        Id = when,
        CreateTime = when,
        Source = source,
        Hash = text,
        Size = text.Length,
        Type = PasteType.Text,
        Item = new PasteItem { Text = text, Hash = text, Size = text.Length }
    };
}

var fresh = Make("apple", "UNAS", 1);
var today = Make("banana", "michael的MacBook Pro", 6);
var week = Make("cherry", "UNAS", 24 * 5);
var month = Make("durian", "UNAS", 24 * 20);
var old = Make("elderberry", "UNAS", 24 * 60);
var local = Make("fig", "", 2);

// --- text ---
Check("empty query keeps everything",
    PasteFilter.Passes(fresh, "", PasteFilter.AllTime, null, now));
Check("query matches text case-insensitively",
    PasteFilter.Passes(fresh, "APP", PasteFilter.AllTime, null, now));
Check("query miss is filtered out",
    !PasteFilter.Passes(fresh, "zzz", PasteFilter.AllTime, null, now));

// --- source ---
Check("source filter keeps the matching device",
    PasteFilter.Passes(today, "", PasteFilter.AllTime, "michael的MacBook Pro", now));
Check("source filter drops other devices",
    !PasteFilter.Passes(fresh, "", PasteFilter.AllTime, "michael的MacBook Pro", now));
Check("empty source value is a real filter (this device)",
    PasteFilter.Passes(local, "", PasteFilter.AllTime, "", now));
Check("null source means all sources",
    PasteFilter.Passes(fresh, "", PasteFilter.AllTime, null, now)
    && PasteFilter.Passes(local, "", PasteFilter.AllTime, null, now));

// --- time buckets ---
Check("today keeps items from today",
    PasteFilter.Passes(today, "", PasteFilter.Today, null, now));
Check("today drops yesterday's item",
    !PasteFilter.Passes(week, "", PasteFilter.Today, null, now));
Check("7 days keeps 5 days ago",
    PasteFilter.Passes(week, "", PasteFilter.Last7Days, null, now));
Check("7 days drops 20 days ago",
    !PasteFilter.Passes(month, "", PasteFilter.Last7Days, null, now));
Check("30 days keeps 20 days ago",
    PasteFilter.Passes(month, "", PasteFilter.Last30Days, null, now));
Check("30 days drops 60 days ago",
    !PasteFilter.Passes(old, "", PasteFilter.Last30Days, null, now));

// --- combinations ---
Check("query + source + time all apply",
    PasteFilter.Passes(week, "cherry", PasteFilter.Last30Days, "UNAS", now)
    && !PasteFilter.Passes(week, "cherry", PasteFilter.Today, "UNAS", now)
    && !PasteFilter.Passes(week, "cherry", PasteFilter.Last30Days, "other", now));

Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;