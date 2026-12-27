using System.Text;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class TaskbarPinSyncTests
{
    [Fact]
    public void ExtractUwpAumidsFromFavoritesBytes_ReturnsDeduplicatedStoreAumids()
    {
        string blob =
            "junk\0\0" +
            "Microsoft.WindowsStore_8wekyb3d8bbwe!App\0" +
            "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App\0" +
            "Microsoft.WindowsStore_8wekyb3d8bbwe!App\0" +
            "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel\0" +
            "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App\0";

        byte[] raw = Encoding.Unicode.GetBytes(blob);
        List<string> aumids = WindowsTaskbarPinWatcher.ExtractUwpAumidsFromFavoritesBytes(raw);

        Assert.Equal(3, aumids.Count);
        Assert.Contains("Microsoft.WindowsStore_8wekyb3d8bbwe!App", aumids);
        Assert.Contains("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", aumids);
        Assert.Contains("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", aumids);
    }

    [Fact]
    public void ExtractUwpAumidsFromFavoritesBytes_HandlesNullOrShortBuffers()
    {
        Assert.Empty(WindowsTaskbarPinWatcher.ExtractUwpAumidsFromFavoritesBytes(null));
        Assert.Empty(WindowsTaskbarPinWatcher.ExtractUwpAumidsFromFavoritesBytes(Array.Empty<byte>()));
        Assert.Empty(WindowsTaskbarPinWatcher.ExtractUwpAumidsFromFavoritesBytes(new byte[8]));
    }
}
