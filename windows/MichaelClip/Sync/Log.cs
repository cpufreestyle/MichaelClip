using System.IO;

namespace MichaelClip.Sync;

// MARK: - Logging
// Writes to %APPDATA%\MichaelClip\michaelclip.log so a sync problem can be
// diagnosed after the fact, the same role NSLog plays on the Apple side.
//
// The file is capped: a chatty peer or a stuck loop once grew it to 37.8 MB in
// an afternoon, which costs disk and makes the log useless to read. Past 2 MB
// it rolls to michaelclip.log.1 and starts over, keeping one generation.

public static class Log
{
    private static readonly object Gate = new();
    private static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MichaelClip", "michaelclip.log");

    private const long MaxBytes = 2 * 1024 * 1024;

    /// A size check is cheap but not free; once per 200 writes is plenty.
    private static int writesSinceCheck;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    /// For expected, high-frequency noise that is not actionable: malformed
    /// packets from unrelated LAN devices, probe retries we choose to ignore.
    /// Kept in the file for post-hoc diagnosis but no longer floods WARN.
    public static void Debug(string message) => Write("DEBUG", message);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var dir = System.IO.Path.GetDirectoryName(Path)!;
                Directory.CreateDirectory(dir);

                if (++writesSinceCheck >= 200)
                {
                    writesSinceCheck = 0;
                    RotateIfNeeded();
                }

                File.AppendAllText(Path,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }

    private static void RotateIfNeeded()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists || info.Length < MaxBytes) return;

            var previous = Path + ".1";
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(Path, previous);
        }
        catch
        {
            // A locked file just means the old generation stays in place.
        }
    }
}