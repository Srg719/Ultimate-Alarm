# Security Architecture & Hardening (`UltimateAlarm`)

`UltimateAlarm` runs a privileged `NT AUTHORITY\SYSTEM` Windows Service (`UltimateAlarmService`) in Session 0 alongside an unprivileged interactive UI and audio worker in the active console session (Session 1). Because cross-session Windows services are a high-value local privilege escalation (LPE) and tamper surface, every privilege boundary in `UltimateAlarm` is explicitly hardened.

---

## Privilege Boundary Overview

```text
+-----------------------------------------------------------------------+
| Session 0 — NT AUTHORITY\SYSTEM (UltimateAlarmService)                |
|  • Scheduler, kernel RTC WaitableTimer, Task Scheduler WakeToRun      |
|  • Hardened Named Pipe Server (\\.\pipe\UltimateAlarmPipe)            |
|  • Server-side Challenge/PIN Verification & Active-Ring Anti-Tamper   |
|  • DPAPI-protected HMAC-SHA256 sealing of data\alarms.json            |
|  • Launches Audio Worker via WTSQueryUserToken (Interactive User)     |
|    or LocalSystem fallback ONLY at pre-login LogonUI                  |
+-----------------------------------+-----------------------------------+
                                    | Named Pipe IPC (NetworkSid DENY,
                                    | 1 MB max, 3s async read timeout,
                                    | client impersonation + rate limits)
+-----------------------------------v-----------------------------------+
| Session 1 — Interactive Standard User (Tray UI / Audio Worker / CLI)  |
|  • Custom Dark-Chrome Dashboard & Hardened Dismiss Challenge UI       |
|  • Multi-output WASAPI playback under real user audio session         |
|  • Synchronize-only access to Global\UltimateAlarmStopEvent           |
+-----------------------------------------------------------------------+
```

---

## Implemented Security Controls

| Threat Class / CWE | Mitigation Implemented | Source Reference |
|---|---|---|
| **Service Binary & Data Folder Tampering (CWE-732, CWE-276)** | `HardenFileSystemAcls` locks the registered service executable (`UltimateAlarm.exe`) and `data\` directory to `SYSTEM` & `Administrators` `FullControl` and `Users` `ReadAndExecute` only (preventing unprivileged deletion of `active_ring.json`, PIN wiping, or binary swap LPE), while `IsSafeNonReparseBinary` blocks junction/symlink binaries. | `src/Core/SecurityHelper.cs` (`HardenFileSystemAcls`, `IsSafeNonReparseBinary`), `src/Service/AlarmService.cs` |
| **Server-Side Challenge Bypass & Active-Ring Tampering** | `AlarmService` generates challenges (`Math`, `TypeCode`, `Pin`) via CSPRNG inside Session 0 and verifies `DISMISS` answers/PINs server-side using constant-time comparison (`FixedTimeEquals`). While a real alarm rings, `AlarmService` blocks `DELETE_ALARM`, disabling alarms, or lowering/muting audio policy until the challenge is solved. | `src/Service/AlarmService.cs`, `src/Core/SecurityHelper.cs`, `src/UI/Dialogs.cs` |
| **TOCTOU / Symlink LPE (CWE-367, CWE-377, CWE-59)** | Elevated `schtasks.exe /Create /XML` never reads XML from user-writable folders. Temporary task XML files and the DPAPI seal key live under `%ProgramData%\UltimateAlarm\secure_tmp` with inherited user permissions stripped. | `src/Core/SecurityHelper.cs` (`GetSecureTempDir`, `WriteSecureTempXml`), `src/Core/PowerWakeManager.cs` |
| **Uncontrolled Search Path / Binary Planting (CWE-427)** | System tools (`powercfg.exe`, `schtasks.exe`, `sc.exe`, `netplwiz.exe`) are resolved exclusively from `%SystemRoot%\System32` (and `explorer.exe` from `%SystemRoot%`). Every `CreateProcessAsUser` call passes an explicit `lpApplicationName` alongside the quoted command line. | `src/Core/SecurityHelper.cs` (`ResolveSystemTool`), `src/Service/AlarmService.cs` |
| **Config File Tampering & Integrity Detection** | Every service save seals `data\alarms.json` with a machine-scoped **DPAPI + HMAC-SHA256** tag (`data\alarms.json.hmac`) whose 256-bit key is protected via `ProtectedData(..., DataProtectionScope.LocalMachine)`. Service startup and diagnostics verify the seal. | `src/Core/SecurityHelper.cs` (`TrySealConfigFile`, `VerifyConfigSeal`), `src/Core/AlarmStore.cs` |
| **Remote & Local Named Pipe Abuse** | `\\.\pipe\UltimateAlarmPipe` explicitly **denies** `NetworkSid` (blocks remote SMB access), caps payloads at **1 MB**, enforces **3-second async read timeouts**, limits handler concurrency (max 8), and rate-limits unprivileged IPC writes (90/min). | `src/Core/IpcProtocol.cs`, `src/Service/AlarmService.cs` |
| **Privilege Escalation via Config / Auth Fields** | `IpcProtocol.IsCallerAdminOrSystem` impersonates the pipe client (`RunAsClient`) so `APPLY_SETUP_CONFIG`, `HARDEN_SECURITY`, `SYNC_PC_CLOCK`, and `SET_AUDIO_POLICY` (`AUTOLOCK`) reject non-elevated callers. | `src/Core/IpcProtocol.cs`, `src/Service/AlarmService.cs` |
| **Credential & Dismiss PIN Cryptography** | Default `LocalSystem` mode stores **zero Windows passwords**. Dismiss PINs use **PBKDF2-HMAC-SHA256 (150,000 iterations)** with a 256-bit CSPRNG salt (`v2$`, backward-compatible with v1 SHA-1), constant-time verification, IPC hash redaction (`__CONFIGURED__`), progressive brute-force lockouts (15s → 120s), and authenticated current-PIN verification on `SET_DISMISS_PIN`. | `src/Core/SecurityHelper.cs`, `src/Service/AlarmService.cs`, `src/UI/Dialogs.cs` |
| **Kernel Object Tampering / Alarm Silencing** | `Global\UltimateAlarmStopEvent` grants `AuthenticatedUserSid` **`Synchronize`-only** rights (no `Modify`). `Global\UltimateAlarmStoreMutex` restricts non-admins to `Synchronize \| Modify` (no `WRITE_DAC` / `TakeOwnership`) and recovers cleanly from `AbandonedMutexException`. | `src/Service/AlarmService.cs`, `src/Core/AlarmStore.cs` |
| **UNC/SMB Hash Leakage & WAV OOM DoS** | `CustomWavPath` requires an absolute local drive `.wav` path — blocking UNC paths (`\\server\share`), device paths (`\\.\pipe`), and `..` traversal. `WavAudioData.TryLoad` enforces a **25 MB** file cap and strict header bounds. | `src/Core/SecurityHelper.cs` (`IsSafeLocalWavPath`), `src/Core/AudioRouter.cs` |
| **Outbound Network Hardening (SSRF / Redirects / OOM)** | Optional NTP/HTTPS time sync (`TrustedClock`) and desktop weather (`WeatherService`) use TLS 1.2, strict HTTPS endpoint host allowlists (`api.open-meteo.com`, `geocoding-api.open-meteo.com`, `ipwho.is`, `get.geojs.io`), `AllowAutoRedirect = false`, city input character filtering, and a **64 KB** bounded response cap. | `src/Core/WeatherService.cs`, `src/Core/TimeSyncManager.cs` |
| **Log Forging (CWE-117) & Input Bounds** | `AppLogger` strips `\r`/`\n` and truncates oversized messages; `SanitizeAlarmItem` validates/clamps hours, minutes, snooze, ring duration, catch-up window, repeat days, label length, theme IDs, and total alarm count (max 100). | `src/Core/AlarmStore.cs`, `src/Service/AlarmService.cs` |

---

## Operational Notes

- **Security Audit & Hardening CLI:** Run `ua.exe security-audit` to inspect binary ACLs, `data\` ACLs, DPAPI config seal, and server challenge enforcement, or run `ua.exe harden-security` (as Administrator) / click **Harden Security** in **Power & Security** to enforce ACLs and seal `alarms.json`.
- **Antivirus / SmartScreen:** Locally compiled unsigned executables do not carry an Authenticode certificate. Always build from source via `build.ps1` and inspect the code before granting UAC elevation.
- **No Telemetry:** `UltimateAlarm` sends zero telemetry; outbound requests are strictly limited to user-enabled NTP/HTTPS time verification and optional desktop widget weather lookups.
