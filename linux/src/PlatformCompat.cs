using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia.Platform.Storage;

namespace FortnitePorting.LinuxSupport;

/// <summary>
/// All non-Windows behaviour lives in this class. Patched upstream files only call into it,
/// and always behind an OperatingSystem check, so Windows behaviour stays as upstream wrote it.
/// </summary>
public static class PlatformCompat
{
    private static readonly ConcurrentDictionary<(string Path, DateTime Stamp), Version> BlenderVersionCache = new();

    private static readonly Regex BlenderVersionRegex =
        new(@"^Blender\s+(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.Multiline | RegexOptions.Compiled);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // ---------------------------------------------------------------- file dialogs

    /// <summary>
    /// Upstream uses Path.AbsolutePath.Replace("%20", " "), which leaves every other
    /// percent-escaped character broken. On Linux ask Avalonia for the real local path.
    /// </summary>
    public static string? LocalPath(IStorageItem? item)
    {
        if (item is null) return null;

        return OperatingSystem.IsWindows()
            ? item.Path.AbsolutePath.Replace("%20", " ")
            : item.TryGetLocalPath();
    }

    // ---------------------------------------------------------------- bundled plugin files

    /// <summary>
    /// Relative path of an embedded asset (without the leading slash). Resource names can carry the
    /// Windows backslashes written in plugins/Resources.props, which would become part of a file name on Linux.
    /// </summary>
    public static string AssetRelativePath(Uri asset)
    {
        var path = asset.AbsolutePath[1..];
        return OperatingSystem.IsWindows() ? path : path.Replace('\\', '/');
    }

    /// <summary>Runs a setup step and logs instead of throwing, so one failing step can't skip the ones after it.</summary>
    public static void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to prepare {What}", what);
        }
    }

    // ---------------------------------------------------------------- Blender

    /// <summary>
    /// FileVersionInfo only reads Windows PE resources, so on Linux it returns nothing for the
    /// Blender ELF binary. Ask Blender itself instead ("blender --version").
    /// </summary>
    public static Version? GetBlenderVersion(string blenderPath)
    {
        try
        {
            var key = (blenderPath, File.GetLastWriteTimeUtc(blenderPath));
            if (BlenderVersionCache.TryGetValue(key, out var cached))
                return cached;

            var version = QueryBlenderVersion(blenderPath);
            if (version is not null)
                BlenderVersionCache[key] = version;

            return version;
        }
        catch
        {
            return null;
        }
    }

    private static Version? QueryBlenderVersion(string blenderPath)
    {
        var startInfo = new ProcessStartInfo(blenderPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--version");

        using var process = Process.Start(startInfo);
        if (process is null) return null;

        var output = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync(); // drain so Blender never blocks on a full pipe

        if (!process.WaitForExit(TimeSpan.FromSeconds(20)))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            return null;
        }

        var match = BlenderVersionRegex.Match(output.GetAwaiter().GetResult());
        if (!match.Success) return null;

        return new Version(
            int.Parse(match.Groups[1].Value),
            int.Parse(match.Groups[2].Value),
            match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0);
    }

    /// <summary>
    /// Blender's per-user "scripts/startup" folder. Windows uses %APPDATA%/Blender Foundation/Blender,
    /// but on Linux Blender reads ~/.config/blender (or $XDG_CONFIG_HOME/blender).
    /// </summary>
    public static string BlenderStartupPath(string blenderPath, Version blenderVersion)
    {
        return Path.Combine(BlenderConfigRoot(blenderPath), blenderVersion.ToString(2), "scripts", "startup");
    }

    private static string BlenderConfigRoot(string blenderPath)
    {
        if (OperatingSystem.IsMacOS())
            return Path.Combine(Home, "Library", "Application Support", "Blender");

        // Best effort, not verified: the Flatpak sandbox keeps its config under ~/.var/app.
        if (blenderPath.Contains("org.blender.Blender", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Home, ".var", "app", "org.blender.Blender", "config", "blender");

        var xdgConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var configHome = string.IsNullOrWhiteSpace(xdgConfigHome) ? Path.Combine(Home, ".config") : xdgConfigHome;
        return Path.Combine(configHome, "blender");
    }

    // ---------------------------------------------------------------- launching

    /// <summary>
    /// Runs real programs (ELF binaries and shebang scripts) directly instead of handing them to
    /// xdg-open. Returns false when the caller should fall back to the normal shell-execute path.
    /// Only looks at the file header because some file systems (NTFS, exFAT) mark every file executable.
    /// </summary>
    public static bool TryLaunchNative(string location)
    {
        if (OperatingSystem.IsWindows() || !IsNativeExecutable(location))
            return false;

        Process.Start(new ProcessStartInfo { FileName = location, UseShellExecute = false });
        return true;
    }

    private static bool IsNativeExecutable(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;

            const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(path) & anyExecute) == 0) return false;

            Span<byte> magic = stackalloc byte[4];
            using var stream = File.OpenRead(path);
            var read = stream.Read(magic);

            var isShebang = read >= 2 && magic[0] == 0x23 && magic[1] == 0x21;                              // "#!"
            var isElf = read == 4 && magic[0] == 0x7F && magic[1] == 0x45 && magic[2] == 0x4C && magic[3] == 0x46; // 0x7F "ELF"
            return isShebang || isElf;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Replacement for "explorer /select": open the containing folder in the default file manager.</summary>
    public static void RevealInFileManager(string location)
    {
        try
        {
            var folder = Directory.Exists(location) ? location : Path.GetDirectoryName(location);
            if (string.IsNullOrEmpty(folder)) return;

            Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { folder }, UseShellExecute = false });
        }
        catch
        {
            // no xdg-open available, nothing sensible left to try
        }
    }

    // ---------------------------------------------------------------- URL scheme (login callback)

    /// <summary>
    /// Linux counterpart of the Windows registry entry: a .desktop file that claims x-scheme-handler/{scheme}.
    /// </summary>
    public static void RegisterUrlScheme(string scheme, string? applicationPath)
    {
        if (!OperatingSystem.IsLinux()) return;

        // Inside an AppImage the process runs from a temporary mount that changes on every launch.
        // The .AppImage file itself (exported as $APPIMAGE) is the stable thing to register.
        var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        if (!string.IsNullOrEmpty(appImagePath))
            applicationPath = appImagePath;

        if (string.IsNullOrEmpty(applicationPath)) return;

        // Exec= needs special escaping for these characters. Skip rather than risk writing a broken entry.
        if (applicationPath.IndexOfAny(['"', '`', '$', '\\', '%']) >= 0) return;

        try
        {
            var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrWhiteSpace(dataHome))
                dataHome = Path.Combine(Home, ".local", "share");

            var applicationsFolder = Path.Combine(dataHome, "applications");
            Directory.CreateDirectory(applicationsFolder);

            var desktopFileName = $"{scheme}-url-handler.desktop";
            var desktopFilePath = Path.Combine(applicationsFolder, desktopFileName);

            var exec = applicationPath.Contains(' ') ? $"\"{applicationPath}\"" : applicationPath;
            var content =
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=Fortnite Porting\n" +
                $"Exec={exec} %u\n" +
                "NoDisplay=true\n" +
                "Terminal=false\n" +
                $"MimeType=x-scheme-handler/{scheme};\n";

            if (File.Exists(desktopFilePath) && File.ReadAllText(desktopFilePath) == content)
                return; // already registered, don't spawn xdg-mime on every start

            File.WriteAllText(desktopFilePath, content);

            RunQuietly("xdg-mime", "default", desktopFileName, $"x-scheme-handler/{scheme}");
            RunQuietly("update-desktop-database", applicationsFolder);
        }
        catch
        {
            // a missing url handler only breaks the browser login callback
        }
    }

    private static void RunQuietly(string fileName, params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo);
            process?.WaitForExit(TimeSpan.FromSeconds(10));
        }
        catch
        {
            // tool not installed
        }
    }
}
