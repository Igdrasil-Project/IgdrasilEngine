using System.Reflection;
using System.Runtime.InteropServices;
using SharpFont;

namespace IgdrasilEngine.Engine.Bifrost.Primitives;

internal static class FreeTypeNativeLibrary
{
    internal static void InstallResolver()
    {
        try
        {
            // SharpFont registers its own resolver from its static constructors and throws when one
            // is already registered, so let it initialize first and keep ours only as a fallback.
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(FT).TypeHandle);
            NativeLibrary.SetDllImportResolver(typeof(Library).Assembly, Resolve);
        }
        catch (InvalidOperationException)
        {
            // An application already provided the resolver for SharpFont.
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != "freetype6") return IntPtr.Zero;
        if (NativeLibrary.TryLoad(name, assembly, searchPath, out var existing)) return existing;
        if (NativeLibrary.TryLoad("freetype", typeof(FreeTypeNativeLibrary).Assembly, searchPath, out var bundled))
            return bundled;

        var systemLibrary = OperatingSystem.IsMacOS() ? "libfreetype.6.dylib" : "libfreetype.so.6";
        return !OperatingSystem.IsWindows() && NativeLibrary.TryLoad(systemLibrary, assembly, searchPath, out var system)
            ? system
            : IntPtr.Zero;
    }
}
