using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Playnite.Linux
{
    /// <summary>
    /// Maps the Windows-style DllImport names used by the SDL bindings ("SDL2",
    /// "SDL2_mixer") to the sonames Linux distributions ship.
    /// </summary>
    internal static class NativeLibraries
    {
        [ModuleInitializer]
        internal static void Init()
        {
            NativeLibrary.SetDllImportResolver(typeof(NativeLibraries).Assembly, Resolve);
        }

        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            string[] candidates = name switch
            {
                "SDL2" => new[] { "libSDL2-2.0.so.0", "libSDL2.so" },
                "SDL2_mixer" => new[] { "libSDL2_mixer-2.0.so.0", "libSDL2_mixer.so" },
                _ => null
            };

            if (candidates != null)
            {
                foreach (var candidate in candidates)
                {
                    if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
                    {
                        return handle;
                    }
                }
            }

            // Default resolution for everything else (libc etc.).
            return IntPtr.Zero;
        }
    }
}
