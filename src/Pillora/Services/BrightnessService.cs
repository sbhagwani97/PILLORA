using Pillora.Core;

namespace Pillora.Services;

/// <summary>
/// Reads and sets external desktop monitor brightness via DDC/CI (dxva2.dll).
/// Gracefully returns null if the connected monitor doesn't expose DDC/CI (e.g., some laptop eDP panels).
/// </summary>
public static class BrightnessService
{
    public static int? TryGetMonitorBrightness(IntPtr hMonitor)
    {
        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                return null;

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
                return null;

            try
            {
                if (NativeMethods.GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                {
                    return (int)Math.Round(((cur - min) / (double)(max - min)) * 100.0);
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch { }

        return null;
    }

    public static bool TrySetMonitorBrightness(IntPtr hMonitor, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                return false;

            var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
                return false;

            try
            {
                if (NativeMethods.GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                {
                    uint target = (uint)Math.Round(min + (max - min) * (percent / 100.0));
                    return NativeMethods.SetMonitorBrightness(monitors[0].hPhysicalMonitor, target);
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch { }

        return false;
    }
}
