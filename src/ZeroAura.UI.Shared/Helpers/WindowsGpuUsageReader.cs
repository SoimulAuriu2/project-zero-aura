using System.Runtime.InteropServices;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Lightweight native Windows PDH GPU utilization reader (\GPU Engine(*engtype_3D)\Utilization Percentage).
/// Zero external packages, low overhead, returns 0% safely on VMs or hosts without WDDM GPU counters.
/// </summary>
public sealed class WindowsGpuUsageReader : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const string CounterPath = @"\GPU Engine(*engtype_3D)\Utilization Percentage";

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItem
    {
        public IntPtr SzName;
        public PdhFmtCounterValue FmtValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr hCounter,
        uint dwFormat,
        ref uint lpdwBufferSize,
        ref uint lpdwItemCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);

    private IntPtr _query;
    private IntPtr _counter;
    private bool _primed;
    private bool _failed;
    private bool _disposed;
    private readonly object _sync = new();

    public double SamplePercent()
    {
        lock (_sync) return SampleLocked();
    }

    private double SampleLocked()
    {
        if (_disposed || _failed) return 0.0;

        try
        {
            if (_query == IntPtr.Zero)
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0 || _query == IntPtr.Zero)
                {
                    _failed = true;
                    return 0.0;
                }
                if (PdhAddEnglishCounterW(_query, CounterPath, IntPtr.Zero, out _counter) != 0 || _counter == IntPtr.Zero)
                {
                    Dispose();
                    _failed = true;
                    return 0.0;
                }
            }

            if (PdhCollectQueryData(_query) != 0)
            {
                return 0.0;
            }

            if (!_primed)
            {
                _primed = true;
                return 0.0;
            }

            uint bufSize = 0;
            uint itemCount = 0;
            uint status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref bufSize, ref itemCount, IntPtr.Zero);
            if (status != PdhMoreData || bufSize == 0)
            {
                return 0.0;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)bufSize);
            try
            {
                status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref bufSize, ref itemCount, buffer);
                if (status != 0 || itemCount == 0) return 0.0;

                double total = 0.0;
                int itemSize = Marshal.SizeOf<PdhFmtCounterValueItem>();
                for (int i = 0; i < itemCount; i++)
                {
                    IntPtr itemPtr = IntPtr.Add(buffer, i * itemSize);
                    var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(itemPtr);
                    if (item.FmtValue.CStatus == 0 && !double.IsNaN(item.FmtValue.DoubleValue) && !double.IsInfinity(item.FmtValue.DoubleValue))
                    {
                        total += item.FmtValue.DoubleValue;
                    }
                }

                return Math.Max(0.0, Math.Min(100.0, total));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            _failed = true;
            return 0.0;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_query != IntPtr.Zero)
            {
                try { PdhCloseQuery(_query); } catch { }
                _query = IntPtr.Zero;
                _counter = IntPtr.Zero;
            }
        }
    }
}
