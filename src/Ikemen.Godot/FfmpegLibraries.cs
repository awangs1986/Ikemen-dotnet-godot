using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using FFmpeg.AutoGen.Native;

namespace Ikemen.Godot;

internal static class FfmpegLibraries
{
    private static readonly Lazy<bool> Initialized = new(Initialize);

    public static void EnsureAvailable() => _ = Initialized.Value;

    private static bool Initialize()
    {
        if (OperatingSystem.IsWindows())
        {
            // The app ships the original FFmpeg build in lib/. Content directories may
            // contain mods and do not participate in native library discovery.
            var executableDirectory = Path.GetDirectoryName(Environment.ProcessPath);
            var libraryDirectory = executableDirectory is null ? null : Path.Combine(executableDirectory, "lib");
            if (libraryDirectory is null || !File.Exists(Path.Combine(libraryDirectory, "avformat-61.dll")))
                libraryDirectory = Path.Combine(AppContext.BaseDirectory, "lib");
            if (!File.Exists(Path.Combine(libraryDirectory, "avformat-61.dll")))
                throw new DllNotFoundException("FFmpeg 7.1 was not found in lib/ in the application directory.");

            DynamicallyLoadedBindings.FunctionResolver = new WindowsApplicationLibraries();
            ffmpeg.RootPath = libraryDirectory;
        }
        else
        {
            ffmpeg.RootPath = "";
        }

        DynamicallyLoadedBindings.ThrowErrorIfFunctionNotFound = true;
        CheckMajor(ffmpeg.avformat_version(), 61, "avformat");
        CheckMajor(ffmpeg.avcodec_version(), 61, "avcodec");
        CheckMajor(ffmpeg.avutil_version(), 59, "avutil");
        CheckMajor(ffmpeg.swscale_version(), 8, "swscale");
        return true;
    }

    private static void CheckMajor(uint version, uint expected, string library)
    {
        if ((version >> 16) != expected)
            throw new DllNotFoundException($"FFmpeg 7.1 requires {library} major version {expected}. Found {version >> 16}.");
    }

    private sealed class WindowsApplicationLibraries : WindowsFunctionResolver
    {
        protected override IntPtr LoadNativeLibrary(string libraryName)
        {
            const uint dllDirectory = 0x100;
            const uint system32 = 0x800;
            return LoadLibraryEx(libraryName, IntPtr.Zero, dllDirectory | system32);
        }

        [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
    }
}
