using System.Diagnostics;
using System.Net.NetworkInformation;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>Current download and upload speed of the connection this PC uses for the internet, in bytes per second.</summary>
public sealed class NetworkSpeedReader
{
    private NetworkInterface? _adapter;
    private long _down, _up;
    private readonly Stopwatch _sinceRead = new();
    private readonly Stopwatch _sinceSearch = new();

    /// <summary>Not for the UI thread, and one call at a time. The first call after a change of adapter returns zero.</summary>
    public (double Down, double Up) Read()
    {
        // Listing the adapters costs far more than reading one, so look again only now and then.
        if (_adapter == null || _sinceSearch.Elapsed.TotalSeconds > 30)
        {
            string? before = _adapter?.Id;
            _adapter = FindAdapter();
            _sinceSearch.Restart();
            if (_adapter?.Id != before) _sinceRead.Reset();
        }
        if (_adapter == null) return default;
        try
        {
            var s = _adapter.GetIPStatistics();
            double seconds = _sinceRead.Elapsed.TotalSeconds;
            var speed = _sinceRead.IsRunning && seconds > 0.2
                ? (Math.Max(0, s.BytesReceived - _down) / seconds, Math.Max(0, s.BytesSent - _up) / seconds)
                : default;
            (_down, _up) = (s.BytesReceived, s.BytesSent);
            _sinceRead.Restart();
            return speed;
        }
        catch (NetworkInformationException)
        {
            _adapter = null; // Unplugged or switched off; search again next time.
            return default;
        }
    }

    // With a VPN two adapters carry the same data, so take the busiest one instead of adding them up.
    private static NetworkInterface? FindAdapter()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .OrderByDescending(n => n.GetIPStatistics().BytesReceived)
                .FirstOrDefault();
        }
        catch (NetworkInformationException) { return null; }
    }
}
