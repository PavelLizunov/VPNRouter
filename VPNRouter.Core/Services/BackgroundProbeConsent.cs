#if !PLATFORM_ANDROID
namespace VPNRouter.Core.Services;

// Separate per-user device-local consent marker for desktop "Help the project"
// background probes. Strictly independent of connection-reports.v1 (#832) and
// never stored in AppSettings, profile exports, or Windows ProgramData.
internal sealed class BackgroundProbeConsent(string? directory)
{
    private const string MarkerName = "background-probes.v1";
    private static ReadOnlySpan<byte> EnabledMarker => "opt-in-probes-v1"u8;

    internal static BackgroundProbeConsent ForCurrentUser()
    {
        if (!OperatingSystem.IsWindows())
            return new(AppPaths.DataDir);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(!AppPaths.IsWindowsLocalSystem && Path.IsPathFullyQualified(local)
            ? Path.Combine(local, "VPNRouter") : null);
    }

    internal static bool ClearForCurrentUser()
    {
        try { return ForCurrentUser().Write(false); }
        catch { return false; }
    }

    internal bool Read()
    {
        try
        {
            if (directory == null || !Path.IsPathFullyQualified(directory) ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;
            var path = Path.Combine(directory, MarkerName);
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                file.Length != EnabledMarker.Length) return false;
            using var stream = File.OpenRead(path);
            Span<byte> bytes = stackalloc byte[EnabledMarker.Length];
            stream.ReadExactly(bytes);
            return stream.ReadByte() == -1 && bytes.SequenceEqual(EnabledMarker);
        }
        catch { return false; }
    }

    internal bool Write(bool enabled)
    {
        string? temporary = null;
        try
        {
            if (directory == null || !Path.IsPathFullyQualified(directory)) return false;
            var path = Path.Combine(directory, MarkerName);
            if (!enabled)
            {
                if (new DirectoryInfo(directory).LinkTarget != null) return false;
                try { File.Delete(path); }
                catch (DirectoryNotFoundException) { }
                return true;
            }

            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(directory);
            else
                AppPaths.EnsurePrivateUnixDirectory(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;

            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = AppPaths.PrivateUnixFileMode;
            var candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(candidate, options))
            {
                temporary = candidate;
                stream.Write(EnabledMarker);
                stream.Flush(flushToDisk: true);
            }
            File.Move(candidate, path, overwrite: true);
            temporary = null;
            return true;
        }
        catch { return false; }
        finally
        {
            if (temporary != null)
            {
                try { File.Delete(temporary); } catch { }
            }
        }
    }
}
#endif
