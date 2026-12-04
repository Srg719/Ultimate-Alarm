using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace UltimateAlarm.Core
{
    /// <summary>
    /// Independent, internet-backed monotonic clock immune to dead CMOS batteries and PC clock resets.
    /// Fetches verified UTC time from NTP (UDP 123) with HTTPS Date-header fallback,
    /// anchors it to monotonic GetTickCount64(), and converts to the user's chosen timezone.
    /// </summary>
    public static class TrustedClock
    {
        private static readonly object _syncLock = new object();
        private static readonly string[] NtpServers = new string[]
        {
            "time.google.com",
            "time.cloudflare.com",
            "pool.ntp.org",
            "time.windows.com",
            "time.nist.gov"
        };

        private static readonly string[] HttpsTimeUrls = new string[]
        {
            "https://www.google.com/generate_204",
            "https://www.cloudflare.com/",
            "https://www.microsoft.com/"
        };

        private static bool _hasInternetAnchor;
        private static DateTime _anchorUtc = DateTime.MinValue;
        private static ulong _anchorTickMs;
        private static string _syncSource = "Unverified PC Clock (Not Synced)";
        private static DateTime _lastSyncUtc = DateTime.MinValue;
        private static string _lastError = "";

        public static bool IsInternetSynced
        {
            get
            {
                lock (_syncLock)
                {
                    return _hasInternetAnchor;
                }
            }
        }

        public static string SyncSource
        {
            get
            {
                lock (_syncLock)
                {
                    return _syncSource;
                }
            }
        }

        public static string LastError
        {
            get
            {
                lock (_syncLock)
                {
                    return _lastError;
                }
            }
        }

        public static DateTime LastSyncUtc
        {
            get
            {
                lock (_syncLock)
                {
                    return _lastSyncUtc;
                }
            }
        }

        public static TimeZoneInfo ResolveTimeZone(string timeZoneId)
        {
            if (!string.IsNullOrEmpty(timeZoneId))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                }
                catch
                {
                    // Fall back to system local timezone if ID is invalid.
                }
            }
            return TimeZoneInfo.Local;
        }

        public static DateTime GetUtcNow()
        {
            lock (_syncLock)
            {
                if (_hasInternetAnchor)
                {
                    ulong nowTick = NativeMethods.GetTickCount64();
                    ulong elapsedMs = nowTick >= _anchorTickMs ? (nowTick - _anchorTickMs) : 0;
                    return _anchorUtc.AddMilliseconds((double)elapsedMs);
                }
            }
            return DateTime.UtcNow;
        }

        public static DateTime GetNow(string timeZoneId)
        {
            DateTime utc = GetUtcNow();
            TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
            return TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        }

        public static double GetPcClockDriftSeconds(string timeZoneId)
        {
            if (!IsInternetSynced)
            {
                return 0.0;
            }
            DateTime trustedLocal = GetNow(timeZoneId);
            return (trustedLocal - DateTime.Now).TotalSeconds;
        }

        public static bool IsPcClockLikelyDeadCmos()
        {
            DateTime pc = DateTime.Now;
            return pc.Year < 2025 || pc.Year > 2095;
        }

        /// <summary>
        /// Adopts a trusted UTC timestamp obtained from another process (e.g., AlarmService over IPC).
        /// </summary>
        public static void ApplyExternalAnchor(DateTime trustedUtc, string source, DateTime lastSyncUtc)
        {
            if (trustedUtc.Year < 2024 || trustedUtc.Year > 2099)
            {
                return;
            }
            DateTime utc = trustedUtc.Kind == DateTimeKind.Utc
                ? trustedUtc
                : DateTime.SpecifyKind(trustedUtc, DateTimeKind.Utc);
            ulong tick = NativeMethods.GetTickCount64();
            lock (_syncLock)
            {
                _anchorUtc = utc;
                _anchorTickMs = tick;
                _hasInternetAnchor = true;
                _syncSource = string.IsNullOrEmpty(source) ? "Service Internet Sync" : source;
                _lastSyncUtc = lastSyncUtc.Year >= 2024 ? lastSyncUtc : utc;
                _lastError = "";
            }
        }

        /// <summary>
        /// Queries internet time servers (NTP UDP/123 first, then HTTPS Date header fallback)
        /// and anchors the monotonic clock without relying on the local PC CMOS clock.
        /// </summary>
        public static bool SyncFromInternet(int perServerTimeoutMs, out string sourceOut, out string errorOut)
        {
            sourceOut = "";
            errorOut = "";
            int timeout = Math.Max(1200, Math.Min(8000, perServerTimeoutMs));
            List<string> errors = new List<string>();

            // 1. Try NTP (UDP 123) servers first — fast, accurate, no rate limits.
            for (int i = 0; i < NtpServers.Length; i++)
            {
                string server = NtpServers[i];
                DateTime utc;
                string err;
                if (TryQueryNtpUtc(server, timeout, out utc, out err))
                {
                    ulong tick = NativeMethods.GetTickCount64();
                    string src = "NTP (" + server + ")";
                    lock (_syncLock)
                    {
                        _anchorUtc = utc;
                        _anchorTickMs = tick;
                        _hasInternetAnchor = true;
                        _syncSource = src;
                        _lastSyncUtc = utc;
                        _lastError = "";
                    }
                    sourceOut = src;
                    AppLogger.Info("TimeSync", "Internet time synced via " + src + " -> UTC " + utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    return true;
                }
                if (!string.IsNullOrEmpty(err))
                {
                    errors.Add(server + ": " + err);
                }
            }

            // 2. Fallback to HTTPS HEAD Date header (works even when UDP 123 is blocked by ISP/firewall).
            EnsureTls12Enabled();
            for (int i = 0; i < HttpsTimeUrls.Length; i++)
            {
                string url = HttpsTimeUrls[i];
                DateTime utc;
                string err;
                if (TryQueryHttpsDateUtc(url, timeout + 1000, out utc, out err))
                {
                    ulong tick = NativeMethods.GetTickCount64();
                    Uri uri = new Uri(url);
                    string src = "HTTPS (" + uri.Host + ")";
                    lock (_syncLock)
                    {
                        _anchorUtc = utc;
                        _anchorTickMs = tick;
                        _hasInternetAnchor = true;
                        _syncSource = src;
                        _lastSyncUtc = utc;
                        _lastError = "";
                    }
                    sourceOut = src;
                    AppLogger.Info("TimeSync", "Internet time synced via " + src + " -> UTC " + utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    return true;
                }
                if (!string.IsNullOrEmpty(err))
                {
                    errors.Add(url + ": " + err);
                }
            }

            string summary = errors.Count > 0 ? errors[0] : "No internet connection.";
            lock (_syncLock)
            {
                _lastError = summary;
            }
            errorOut = summary;
            AppLogger.Warn("TimeSync", "Failed to sync internet time from all sources. Last error: " + summary);
            return false;
        }

        public static bool SyncFromInternet()
        {
            string src;
            string err;
            return SyncFromInternet(3000, out src, out err);
        }

        public static TimeSyncSnapshot BuildSnapshot(AlarmConfig cfg)
        {
            string tzId = (cfg != null && !string.IsNullOrEmpty(cfg.TimeZoneId))
                ? cfg.TimeZoneId
                : TimeZoneInfo.Local.Id;
            TimeZoneInfo tz = ResolveTimeZone(tzId);
            DateTime utcNow = GetUtcNow();
            DateTime localNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz);
            bool synced = IsInternetSynced;
            double drift = synced ? (localNow - DateTime.Now).TotalSeconds : 0.0;

            TimeSyncSnapshot snap = new TimeSyncSnapshot();
            snap.IsInternetSynced = synced;
            snap.SyncSource = SyncSource;
            snap.TimeZoneId = tz.Id;
            snap.TimeZoneDisplayName = tz.DisplayName;
            snap.HasUserSelectedTimeZone = cfg != null && !string.IsNullOrEmpty(cfg.TimeZoneId);
            snap.CurrentTimeIso = localNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            snap.CurrentUtcIso = utcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            DateTime lastSync = LastSyncUtc;
            snap.LastSyncUtcIso = lastSync.Year >= 2024
                ? lastSync.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
                : "";
            snap.PcClockDriftSeconds = Math.Round(drift, 1);
            snap.PcClockSuspect = (synced && Math.Abs(drift) >= 60.0) || IsPcClockLikelyDeadCmos();
            snap.TimeVerifiedByUser = cfg != null && cfg.TimeVerifiedByUser;
            snap.LastUserVerifiedUtcIso = cfg != null ? (cfg.LastUserVerifiedUtcIso ?? "") : "";
            snap.LastError = LastError;
            return snap;
        }

        /// <summary>
        /// Sets the Windows OS system clock to the verified internet UTC time.
        /// Requires Administrator or LocalSystem privilege (SE_SYSTEMTIME_NAME).
        /// </summary>
        public static bool TrySyncWindowsClock(out string error)
        {
            error = "";
            if (!IsInternetSynced)
            {
                string src;
                if (!SyncFromInternet(3500, out src, out error))
                {
                    if (string.IsNullOrEmpty(error)) error = "Cannot sync PC clock without internet time.";
                    return false;
                }
            }

            try
            {
                DateTime utc = GetUtcNow();
                NativeMethods.SYSTEMTIME st = new NativeMethods.SYSTEMTIME();
                st.wYear = (ushort)utc.Year;
                st.wMonth = (ushort)utc.Month;
                st.wDayOfWeek = (ushort)utc.DayOfWeek;
                st.wDay = (ushort)utc.Day;
                st.wHour = (ushort)utc.Hour;
                st.wMinute = (ushort)utc.Minute;
                st.wSecond = (ushort)utc.Second;
                st.wMilliseconds = (ushort)utc.Millisecond;

                if (!NativeMethods.SetSystemTime(ref st))
                {
                    int win32 = Marshal.GetLastWin32Error();
                    error = "SetSystemTime failed (Win32 error " + win32 + "). Administrator or Service privilege required.";
                    AppLogger.Warn("TimeSync", error);
                    return false;
                }

                AppLogger.Info("TimeSync", "Windows PC system clock updated to verified internet UTC " + utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string FormatDriftHuman(double driftSeconds)
        {
            double abs = Math.Abs(driftSeconds);
            string dir = driftSeconds >= 0 ? "behind" : "ahead";
            if (abs < 2.0) return "in sync";
            if (abs < 60.0) return string.Format(CultureInfo.InvariantCulture, "{0:0}s {1}", abs, dir);

            TimeSpan ts = TimeSpan.FromSeconds(abs);
            if (ts.TotalDays >= 365.0)
            {
                int years = (int)(ts.TotalDays / 365.25);
                int days = (int)(ts.TotalDays - years * 365.25);
                return string.Format(CultureInfo.InvariantCulture, "{0}y {1}d {2}", years, Math.Max(0, days), dir);
            }
            if (ts.TotalDays >= 1.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}d {1}h {2}m {3}", (int)ts.TotalDays, ts.Hours, ts.Minutes, dir);
            }
            if (ts.TotalHours >= 1.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}h {1}m {2}", (int)ts.TotalHours, ts.Minutes, dir);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}m {1}s {2}", ts.Minutes, ts.Seconds, dir);
        }

        private static bool TryQueryNtpUtc(string ntpServer, int timeoutMs, out DateTime utcResult, out string error)
        {
            utcResult = DateTime.MinValue;
            error = "";
            try
            {
                IPAddress[] addresses = Dns.GetHostAddresses(ntpServer);
                if (addresses == null || addresses.Length == 0)
                {
                    error = "DNS resolution returned no addresses.";
                    return false;
                }

                IPAddress targetIp = addresses[0];
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        targetIp = addresses[i];
                        break;
                    }
                }

                byte[] ntpData = new byte[48];
                ntpData[0] = 0x1B; // LI = 0, VN = 3, Mode = 3 (Client)

                IPEndPoint ep = new IPEndPoint(targetIp, 123);
                using (Socket socket = new Socket(targetIp.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.ReceiveTimeout = timeoutMs;
                    socket.SendTimeout = timeoutMs;
                    socket.Connect(ep);

                    ulong t1 = NativeMethods.GetTickCount64();
                    socket.Send(ntpData);
                    int received = socket.Receive(ntpData);
                    ulong t4 = NativeMethods.GetTickCount64();

                    if (received < 48)
                    {
                        error = "Short NTP response (" + received + " bytes).";
                        return false;
                    }

                    byte stratum = ntpData[1];
                    if (stratum == 0 || stratum > 15)
                    {
                        error = "Invalid NTP stratum (" + stratum + ").";
                        return false;
                    }

                    const byte serverReplyOffset = 40;
                    ulong intPart = SwapEndianness(BitConverter.ToUInt32(ntpData, serverReplyOffset));
                    ulong fractPart = SwapEndianness(BitConverter.ToUInt32(ntpData, serverReplyOffset + 4));

                    ulong milliseconds = (intPart * 1000UL) + ((fractPart * 1000UL) / 0x100000000UL);
                    // Compensate for half the round-trip network latency
                    ulong halfRtt = (t4 >= t1) ? ((t4 - t1) / 2UL) : 0UL;
                    DateTime networkUtc = (new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                        .AddMilliseconds((double)milliseconds + (double)halfRtt);

                    if (networkUtc.Year < 2024 || networkUtc.Year > 2099)
                    {
                        error = "NTP returned out-of-range year: " + networkUtc.Year;
                        return false;
                    }

                    utcResult = networkUtc;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool TryQueryHttpsDateUtc(string url, int timeoutMs, out DateTime utcResult, out string error)
        {
            utcResult = DateTime.MinValue;
            error = "";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = false;
                req.UserAgent = "UltimateAlarm-TimeSync/1.0";

                ulong t1 = NativeMethods.GetTickCount64();
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    ulong t4 = NativeMethods.GetTickCount64();
                    string dateHeader = resp.Headers["Date"];
                    if (string.IsNullOrEmpty(dateHeader))
                    {
                        error = "HTTP response missing Date header.";
                        return false;
                    }
                    DateTime parsed;
                    if (!DateTime.TryParseExact(
                        dateHeader,
                        "r",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out parsed))
                    {
                        if (!DateTime.TryParse(
                            dateHeader,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                            out parsed))
                        {
                            error = "Could not parse Date header: " + dateHeader;
                            return false;
                        }
                    }

                    ulong halfRtt = (t4 >= t1) ? ((t4 - t1) / 2UL) : 0UL;
                    DateTime utc = DateTime.SpecifyKind(parsed.AddMilliseconds((double)halfRtt), DateTimeKind.Utc);
                    if (utc.Year < 2024 || utc.Year > 2099)
                    {
                        error = "HTTPS Date out-of-range year: " + utc.Year;
                        return false;
                    }
                    utcResult = utc;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static void EnsureTls12Enabled()
        {
            try
            {
                // 3072 = SecurityProtocolType.Tls12 (numeric cast works on .NET 4.0+ runtime)
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
                // Ignore on older runtimes without TLS 1.2 enum support.
            }
        }

        private static uint SwapEndianness(ulong x)
        {
            return (uint)(((x & 0x000000ff) << 24) +
                          ((x & 0x0000ff00) << 8) +
                          ((x & 0x00ff0000) >> 8) +
                          ((x & 0xff000000) >> 24));
        }
    }
}
