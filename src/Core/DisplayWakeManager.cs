using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace UltimateAlarm.Core
{
    public sealed class DisplayWakeReport
    {
        public int PhysicalMonitorCount { get; set; }
        public int DdcMonitorsResponded { get; set; }
        public int DdcWakeCommandsSent { get; set; }
        public bool DetectedMonitorOff { get; set; }
        public bool TopologyResignalTriggered { get; set; }
        public string MonitorNamesSummary { get; set; }
        public string Summary { get; set; }
    }

    /// <summary>
    /// Holds a kernel PowerRequest (DisplayRequired + SystemRequired) while an alarm is ringing.
    /// </summary>
    public sealed class DisplayPowerHold : IDisposable
    {
        private IntPtr _requestHandle = IntPtr.Zero;
        private bool _displaySet;
        private bool _systemSet;
        private bool _disposed;

        public DisplayPowerHold(string reason)
        {
            try
            {
                NativeMethods.REASON_CONTEXT ctx = new NativeMethods.REASON_CONTEXT
                {
                    Version = NativeMethods.POWER_REQUEST_CONTEXT_VERSION,
                    Flags = NativeMethods.POWER_REQUEST_CONTEXT_SIMPLE_STRING,
                    SimpleReasonString = string.IsNullOrEmpty(reason) ? "UltimateAlarm Display Wake" : reason
                };
                IntPtr h = NativeMethods.PowerCreateRequest(ref ctx);
                if (h != IntPtr.Zero && h != new IntPtr(-1))
                {
                    _requestHandle = h;
                    _systemSet = NativeMethods.PowerSetRequest(_requestHandle, NativeMethods.POWER_REQUEST_SYSTEM_REQUIRED);
                    _displaySet = NativeMethods.PowerSetRequest(_requestHandle, NativeMethods.POWER_REQUEST_DISPLAY_REQUIRED);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_requestHandle != IntPtr.Zero)
            {
                try
                {
                    if (_displaySet) NativeMethods.PowerClearRequest(_requestHandle, NativeMethods.POWER_REQUEST_DISPLAY_REQUIRED);
                    if (_systemSet) NativeMethods.PowerClearRequest(_requestHandle, NativeMethods.POWER_REQUEST_SYSTEM_REQUIRED);
                    NativeMethods.CloseHandle(_requestHandle);
                }
                catch { }
                _requestHandle = IntPtr.Zero;
            }
        }
    }

    public static class DisplayWakeManager
    {
        private const byte VcpPowerMode = 0xD6;
        private const uint VcpPowerOn = 0x01;

        public static DisplayWakeReport WakeMonitors(bool allowTopologyResignal, bool assumeDisplayMayBeOff)
        {
            DisplayWakeReport report = new DisplayWakeReport
            {
                MonitorNamesSummary = "",
                Summary = ""
            };

            // Layer 1: Kernel Power Request + Thread Execution State
            DisplayPowerHold transientHold = new DisplayPowerHold("UltimateAlarm Auto-Wake Monitor");
            try
            {
                try
                {
                    NativeMethods.SetThreadExecutionState(
                        NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED | NativeMethods.ES_DISPLAY_REQUIRED);
                }
                catch { }

                // Layer 2: Broadcast SC_MONITORPOWER = MONITOR_ON (-1)
                try
                {
                    IntPtr dummy;
                    NativeMethods.SendMessageTimeout(
                        NativeMethods.HWND_BROADCAST,
                        NativeMethods.WM_SYSCOMMAND,
                        (IntPtr)NativeMethods.SC_MONITORPOWER,
                        (IntPtr)NativeMethods.MONITOR_ON,
                        NativeMethods.SMTO_ABORTIFHUNG,
                        1000,
                        out dummy);
                }
                catch { }

                // Layer 3: Synthetic zero-net-displacement mouse + harmless Shift key-up wake
                try
                {
                    int inputSize = Marshal.SizeOf(typeof(NativeMethods.INPUT));
                    NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[3];

                    inputs[0].type = NativeMethods.INPUT_MOUSE;
                    inputs[0].U.mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = 1,
                        dy = 0,
                        mouseData = 0,
                        dwFlags = NativeMethods.MOUSEEVENTF_MOVE,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    };

                    inputs[1].type = NativeMethods.INPUT_MOUSE;
                    inputs[1].U.mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = -1,
                        dy = 0,
                        mouseData = 0,
                        dwFlags = NativeMethods.MOUSEEVENTF_MOVE,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    };

                    inputs[2].type = NativeMethods.INPUT_KEYBOARD;
                    inputs[2].U.ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = NativeMethods.VK_SHIFT,
                        wScan = 0,
                        dwFlags = NativeMethods.KEYEVENTF_KEYUP,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    };

                    NativeMethods.SendInput((uint)inputs.Length, inputs, inputSize);
                }
                catch { }

                // Layer 4: DDC/CI VCP 0xD6 (Power Mode -> 0x01 On) on every physical monitor
                RunDdcPass(true, report);

                // Layer 5: Conditional HDMI TMDS topology re-signal if display was detected off or force requested
                if (allowTopologyResignal && (report.DetectedMonitorOff || assumeDisplayMayBeOff))
                {
                    Thread.Sleep(350);
                    DisplayWakeReport recheck = new DisplayWakeReport();
                    RunDdcPass(false, recheck);
                    bool stillOffOrUnknown = recheck.DetectedMonitorOff || (report.DdcMonitorsResponded == 0 && assumeDisplayMayBeOff);
                    if (stillOffOrUnknown)
                    {
                        try
                        {
                            int rc = NativeMethods.SetDisplayConfig(
                                0, IntPtr.Zero, 0, IntPtr.Zero,
                                NativeMethods.SDC_APPLY | NativeMethods.SDC_USE_DATABASE_CURRENT);
                            report.TopologyResignalTriggered = (rc == 0);
                        }
                        catch { }
                    }
                }

                Thread.Sleep(200);
            }
            finally
            {
                transientHold.Dispose();
            }

            report.Summary = string.Format(
                CultureInfo.InvariantCulture,
                "Monitors={0} ({1}), DDC_Responded={2}, DDC_WakeSent={3}, DetectedOff={4}, HdmiResignal={5}",
                report.PhysicalMonitorCount,
                string.IsNullOrEmpty(report.MonitorNamesSummary) ? "Default" : report.MonitorNamesSummary,
                report.DdcMonitorsResponded,
                report.DdcWakeCommandsSent,
                report.DetectedMonitorOff,
                report.TopologyResignalTriggered);

            AppLogger.Info("DisplayWake", report.Summary);
            return report;
        }

        public static string ProbeMonitorsSummary()
        {
            DisplayWakeReport probe = new DisplayWakeReport();
            RunDdcPass(false, probe);
            if (probe.PhysicalMonitorCount <= 0)
            {
                return "No physical monitors enumerated in current session (service runs pre-login).";
            }
            string ddcInfo = probe.DdcMonitorsResponded > 0
                ? string.Format(CultureInfo.InvariantCulture, "DDC/CI active ({0}/{1})", probe.DdcMonitorsResponded, probe.PhysicalMonitorCount)
                : "DPMS + PowerRequest active (DDC/CI not reported by driver)";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} display(s): {1}  \u00B7  {2}",
                probe.PhysicalMonitorCount,
                string.IsNullOrEmpty(probe.MonitorNamesSummary) ? "Monitor" : probe.MonitorNamesSummary,
                ddcInfo);
        }

        public static bool PutMonitorsToSleep()
        {
            try
            {
                IntPtr dummy;
                IntPtr res = NativeMethods.SendMessageTimeout(
                    NativeMethods.HWND_BROADCAST,
                    NativeMethods.WM_SYSCOMMAND,
                    (IntPtr)NativeMethods.SC_MONITORPOWER,
                    (IntPtr)NativeMethods.MONITOR_OFF,
                    NativeMethods.SMTO_ABORTIFHUNG,
                    1000,
                    out dummy);
                AppLogger.Info("DisplayWake", "Sent SC_MONITORPOWER MONITOR_OFF for user display test.");
                return res != IntPtr.Zero;
            }
            catch
            {
                return false;
            }
        }

        private static void RunDdcPass(bool sendWake, DisplayWakeReport report)
        {
            List<string> names = new List<string>();
            try
            {
                NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                    delegate(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData)
                    {
                        uint count = 0;
                        if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out count) || count == 0 || count > 32)
                        {
                            return true;
                        }

                        NativeMethods.PHYSICAL_MONITOR[] mons = new NativeMethods.PHYSICAL_MONITOR[count];
                        if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, mons))
                        {
                            return true;
                        }

                        try
                        {
                            for (int i = 0; i < mons.Length; i++)
                            {
                                report.PhysicalMonitorCount++;
                                string desc = (mons[i].szPhysicalMonitorDescription ?? "").Trim();
                                if (!string.IsNullOrEmpty(desc) && !names.Contains(desc))
                                {
                                    names.Add(desc);
                                }

                                IntPtr hPhys = mons[i].hPhysicalMonitor;
                                if (hPhys == IntPtr.Zero) continue;

                                try
                                {
                                    uint pvct, curVal, maxVal;
                                    if (NativeMethods.GetVCPFeatureAndVCPFeatureReply(hPhys, VcpPowerMode, out pvct, out curVal, out maxVal))
                                    {
                                        report.DdcMonitorsResponded++;
                                        if (curVal != VcpPowerOn)
                                        {
                                            report.DetectedMonitorOff = true;
                                        }
                                    }
                                }
                                catch { }

                                if (sendWake)
                                {
                                    try
                                    {
                                        if (NativeMethods.SetVCPFeature(hPhys, VcpPowerMode, VcpPowerOn))
                                        {
                                            report.DdcWakeCommandsSent++;
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        finally
                        {
                            try { NativeMethods.DestroyPhysicalMonitors(count, mons); } catch { }
                        }

                        return true;
                    },
                    IntPtr.Zero);
            }
            catch { }

            report.MonitorNamesSummary = string.Join(", ", names.ToArray());
        }
    }
}
