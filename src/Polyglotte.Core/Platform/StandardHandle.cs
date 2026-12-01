namespace Polyglotte.Core.Platform;

/// <summary>
/// Windows : la sortie standard d'une appli fenêtrée est-elle vraiment redirigée ? Lancée d'un terminal sans
/// redirection, elle n'a pas de handle (null), alors que .NET la dit redirigée ; il faut alors s'attacher à la console
/// du terminal. Redirigée seulement pour un handle valide de fichier ou de tube (<c>GetFileType</c>).
/// </summary>
public static class StandardHandle
{
    public const uint FileTypeUnknown = 0;
    public const uint FileTypeDisk = 1;
    public const uint FileTypeChar = 2;
    public const uint FileTypePipe = 3;

    /// <param name="handle">Valeur de <c>GetStdHandle</c> (0 : aucun ; -1 : INVALID_HANDLE_VALUE).</param>
    /// <param name="fileType">Valeur de <c>GetFileType</c> pour ce handle.</param>
    public static bool IsRedirected(long handle, uint fileType) =>
        handle != 0 && handle != -1 && fileType is FileTypeDisk or FileTypePipe;
}
