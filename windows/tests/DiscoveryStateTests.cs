using MichaelClip.Sync;

// A discovered peer has three distinct UI states. Port > 0 means online;
// Port == 0 + ResolveFailed means "looked, nothing there" (offer diagnose +
// retry); Port == 0 + !ResolveFailed means "still looking" (resolving…).
// Before this fix the last two were indistinguishable, so a dead service
// showed "resolving port…" forever with no way to act on it.

string State(BroadcastDiscovery.BroadcastPeer p) =>
    p.Port > 0 ? "online" : p.ResolveFailed ? "failed" : "resolving";

int failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok) failures++;
}

var resolving = new BroadcastDiscovery.BroadcastPeer("Mac", "172.16.20.247", 0);
Check("fresh peer is resolving, not failed", State(resolving) == "resolving");
Check("fresh peer has no paired port", resolving.Port == 0);

var failed = resolving with { ResolveFailed = true };
Check("failed flag flips state to failed", State(failed) == "failed");
Check("with-expression preserves name", failed.Name == "Mac");
Check("with-expression preserves host", failed.Host == "172.16.20.247");

var recovered = failed with { Port = 49154, ResolveFailed = false };
Check("resolved peer is online", State(recovered) == "online");
Check("recovered peer keeps host", recovered.Host == "172.16.20.247");

// Default value must be false so every existing construction site stays in
// the "resolving" state and only an explicit sweep result marks failure.
Check("ResolveFailed defaults false", new BroadcastDiscovery.BroadcastPeer("X", "h", 0).ResolveFailed == false);

// Record equality is used to detect state changes and drive the UI rebuild;
// the flag must participate, otherwise a resolving->failed flip is invisible.
Check("flag participates in equality", resolving != failed);
Check("equal records compare equal",
    new BroadcastDiscovery.BroadcastPeer("Mac", "172.16.20.247", 0)
    == new BroadcastDiscovery.BroadcastPeer("Mac", "172.16.20.247", 0));

// Relay backoff: a dead peer is skipped for a while after a failed push, but
// recovers automatically once the cooldown expires.
var t0 = new DateTime(2026, 12, 14, 13, 0, 0, DateTimeKind.Utc);
Check("no cooldown before any failure", !PasteRelay.IsCoolingDown(DateTime.MinValue, t0));
Check("cooling down right after failure", PasteRelay.IsCoolingDown(t0, t0.AddSeconds(2)));
Check("still cooling down mid-window", PasteRelay.IsCoolingDown(t0, t0.AddSeconds(30)));
Check("cooldown expires after 60s", !PasteRelay.IsCoolingDown(t0, t0.AddSeconds(61)));
Check("backoff is 60 seconds", PasteRelay.FailureBackoff == TimeSpan.FromSeconds(60));

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
