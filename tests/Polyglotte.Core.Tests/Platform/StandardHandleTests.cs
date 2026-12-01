using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Platform;

public class StandardHandleTests
{
    private const long InvalidHandleValue = -1;

    [Theory]
    [InlineData(0x1234L, StandardHandle.FileTypeDisk)] // « > fichier.txt »
    [InlineData(0x1234L, StandardHandle.FileTypePipe)] // tube : « | », PowerShell, WSL
    public void ValidFileOrPipe_IsRedirected(long handle, uint fileType) =>
        Assert.True(StandardHandle.IsRedirected(handle, fileType));

    [Theory]
    [InlineData(0L, StandardHandle.FileTypeDisk)]                 // appli fenêtrée lancée d'un terminal : pas de handle
    [InlineData(0L, StandardHandle.FileTypeUnknown)]
    [InlineData(InvalidHandleValue, StandardHandle.FileTypePipe)] // INVALID_HANDLE_VALUE
    [InlineData(0x1234L, StandardHandle.FileTypeChar)]            // console : on écrit dans CONOUT$
    [InlineData(0x1234L, StandardHandle.FileTypeUnknown)]
    [InlineData(0x1234L, 0x8000u)]                                // FILE_TYPE_REMOTE
    public void MissingInvalidOrConsoleHandle_IsNotRedirected(long handle, uint fileType) =>
        Assert.False(StandardHandle.IsRedirected(handle, fileType));

    [Fact]
    public void FileTypes_MatchWin32()
    {
        Assert.Equal(0u, StandardHandle.FileTypeUnknown);
        Assert.Equal(1u, StandardHandle.FileTypeDisk);
        Assert.Equal(2u, StandardHandle.FileTypeChar);
        Assert.Equal(3u, StandardHandle.FileTypePipe);
    }
}
