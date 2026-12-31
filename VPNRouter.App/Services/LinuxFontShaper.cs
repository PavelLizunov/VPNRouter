using System.Runtime.InteropServices;

namespace VPNRouter.App.Services;

internal static class LinuxFontShaper
{
    // On glibc a cold fontconfig scan can load the distribution's HarfBuzz before
    // Avalonia loads its copy. A shape plan from one ABI cannot be used by the
    // other. Resolve the bundled library's own calls locally, without changing
    // the global symbol scope of the rest of the application or its children.
    private const int RtldNow = 2;
    private const int RtldDeepBind = 8;
    private static readonly Lazy<nint> Bundled = new(LoadBundled);

    internal static void Prepare()
    {
        if (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            _ = Bundled.Value;
    }

    private static nint LoadBundled()
    {
        const string library = "libHarfBuzzSharp.so";
        var path = Path.Combine(AppContext.BaseDirectory, library);
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "runtimes", "linux-x64", "native", library);
        if (!File.Exists(path)) return 0;

        try
        {
            // Hold one reference for the lifetime of the renderer. The normal
            // HarfBuzzSharp import reopens the same object by its absolute path.
            return OpenLibrary(path, RtldNow | RtldDeepBind);
        }
        catch (DllNotFoundException) { return 0; } // Leave non-glibc loaders to the normal resolver.
        catch (EntryPointNotFoundException) { return 0; }
    }

    [DllImport("libdl.so.2", EntryPoint = "dlopen", ExactSpelling = true)]
    private static extern nint OpenLibrary([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
}
