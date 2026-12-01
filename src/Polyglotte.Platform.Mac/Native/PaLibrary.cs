using System.Reflection;
using System.Runtime.InteropServices;

namespace Polyglotte.Platform.Mac.Native;

/// <summary>
/// Chargement de libPolyglotteAudioMac.dylib : à côté de l'appli (AppContext.BaseDirectory), puis dans
/// ../Frameworks (paquet Polyglotte.app : Contents/Frameworks, cf. scripts/publish-mac.sh), puis la recherche par
/// défaut du système. Version de l'ABI vérifiée.
/// </summary>
internal static class PaLibrary
{
    private static readonly object Gate = new();
    private static bool _resolverSet;
    private static bool _checked;

    /// <summary>Chemins essayés, dans l'ordre.</summary>
    public static IReadOnlyList<string> Candidates { get; } =
    [
        Path.Combine(AppContext.BaseDirectory, PaNative.FileName),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", PaNative.FileName)),
    ];

    /// <summary>Chemin de la dylib chargée (diagnostic), ou null si elle vient de la recherche par défaut.</summary>
    public static string? LoadedFrom { get; private set; }

    /// <summary>
    /// Charge la bibliothèque et vérifie sa version (<see cref="PaNative.ExpectedAbiVersion"/>). Lève
    /// <see cref="PlatformLibraryException"/> (message en français, détail technique) si elle est absente ou d'une autre
    /// version.
    /// </summary>
    public static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_checked) return;
            if (!_resolverSet)
            {
                NativeLibrary.SetDllImportResolver(typeof(PaLibrary).Assembly, Resolve);
                _resolverSet = true;
            }
            int version;
            try
            {
                version = PaNative.AbiVersion();
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                throw new PlatformLibraryException(
                    $"{PaNative.FileName} introuvable ou illisible (cherchée dans : {string.Join(", ", Candidates)}) : {e.Message}", e);
            }
            if (version != PaNative.ExpectedAbiVersion)
                throw new PlatformLibraryException(
                    $"{PaNative.FileName} : ABI version {version}, version {PaNative.ExpectedAbiVersion} attendue ({LoadedFrom ?? "recherche par défaut"}).");
            _checked = true;
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != PaNative.Library) return IntPtr.Zero;
        foreach (var path in Candidates)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle))
            {
                LoadedFrom = path;
                return handle;
            }
        }
        return IntPtr.Zero; // recherche par défaut (DYLD_LIBRARY_PATH…)
    }
}
