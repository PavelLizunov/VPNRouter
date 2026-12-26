#if !PLATFORM_ANDROID
using System.Security.Cryptography;
using System.Text;

namespace VPNRouter.Core.Services;

internal abstract class DesktopConsentMarker(Func<string?> resolveDirectory, string markerName)
{
    protected abstract ReadOnlySpan<byte> EnabledMarker { get; }

    protected static string? CurrentUserDirectory() => OperatingSystem.IsWindows()
        ? WindowsConsentOwner.DirectoryForSession() : AppPaths.DataDir;

    internal bool Read() => ReadGrant().HasValue;

    // Keep the original v1 marker byte-for-byte. A second, local-only file
    // distinguishes successive grants, even on coarse-timestamp filesystems.
    // A legacy marker has no companion and is valid until the first revocation.
    internal Guid? ReadGrant() => WithMarker<Guid?>(false, path =>
    {
        Span<byte> value = stackalloc byte[EnabledMarker.Length];
        if (!ReadExact(path, value) || !value.SequenceEqual(EnabledMarker)) return null;

        Span<byte> token = stackalloc byte[16];
        try
        {
            if (!ReadExact(path + ".grant", token)) return null;
        }
        catch (FileNotFoundException) { return Guid.Empty; }
        var grant = new Guid(token);
        return grant == Guid.Empty ? null : grant;
    });

    private static bool ReadExact(string path, Span<byte> destination)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
            new FileInfo(path).Length != destination.Length) return false;
        using var stream = File.OpenRead(path);
        stream.ReadExactly(destination);
        return stream.ReadByte() == -1;
    }

    internal bool Write(bool enabled) => WithMarker<bool>(true, path =>
    {
        var directory = Path.GetDirectoryName(path)!;
        if (!enabled)
        {
            if (new DirectoryInfo(directory).LinkTarget != null) return false;
            try
            {
                File.Delete(path);
                File.Delete(path + ".grant");
            }
            catch (DirectoryNotFoundException) { }
            return true;
        }

        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(directory);
        else
            AppPaths.EnsurePrivateUnixDirectory(directory);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;

        // Fail closed even when repairing a malformed grant beside a valid
        // old marker. A crash between the two publications leaves consent off.
        File.Delete(path);
        WriteAtomic(path + ".grant", Guid.NewGuid().ToByteArray());
        try { WriteAtomic(path, EnabledMarker); }
        catch
        {
            File.Delete(path + ".grant");
            throw;
        }
        return true;
    });

    // Use the process's own interactive session even for --reset. Do not
    // inspect the elevated account's files if its owner cannot be confirmed.
    private T WithMarker<T>(bool writing, Func<string, T> action)
    {
        try
        {
            var directory = resolveDirectory();
            if (directory == null || !Path.IsPathFullyQualified(directory)) return default!;
            if (!writing && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return default!;
            var path = Path.Combine(directory, markerName);
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
            using var gate = new Mutex(false, "VPNRouter.Consent." + key,
                new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out _);
            try
            {
                // Never wait on the connection path. A competing change vetoes the report.
                if (!gate.WaitOne(writing ? 250 : 0)) return default!;
            }
            catch (AbandonedMutexException) { /* The caller now owns the mutex. */ }
            try { return action(path); }
            finally { gate.ReleaseMutex(); }
        }
        catch { return default!; }
    }

    private static void WriteAtomic(string path, ReadOnlySpan<byte> value)
    {
        string? temporary = null;
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = AppPaths.PrivateUnixFileMode;
            var candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(candidate, options))
            {
                temporary = candidate;
                stream.Write(value);
                stream.Flush(flushToDisk: true);
            }
            File.Move(candidate, path, overwrite: true);
            temporary = null;
        }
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
