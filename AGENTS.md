# AGENTS.md — AI Coding Agent Guide for `gp-split-portable`

This repository contains **GP Split VPN Portable**, a lightweight standalone Windows WinForms GUI (`.NET Framework 4.8`, AnyCPU) that runs `gpclient.exe` (from `yuezk/GlobalProtect-openconnect`) in **IP-whitelist split-tunnel mode** on both **Windows x64** and **Windows ARM64**.

Read this file completely before editing any code.

---

## 1. Repository Layout

```text
gp-split-portable/
├── src/
│   ├── Program.cs          # Entry point, single-instance guard (Mutex + EventWaitHandle), --self-test runner
│   ├── MainForm.cs         # High-DPI WinForms UI (TableLayoutPanel/FlowLayoutPanel), system tray, live whitelist table
│   ├── Models.cs           # AppConfig, WhitelistEntry, WhitelistParser, ConfigStore (JSON + Windows DPAPI encryption)
│   ├── SamlAuth.cs         # Headless SAML/SSO HTTP automation (Entra ID, KMSI, ISAM /pkmslogin.form, callback extraction)
│   ├── NetworkManager.cs   # OS arch detection (IsWow64Process2), gpclient/gpauth lookup, runtime dir/registry prep, split routes, NRPT cleanup
│   ├── VpnController.cs    # Process lifecycle for gpclient.exe, stdout+stderr parsing, auto-reconnect + backoff, sleep resume handling
│   ├── app.manifest        # requireAdministrator + PerMonitorV2 DPI awareness
│   └── vpn.ico             # Multi-size application icon
├── build.ps1               # Compiles src/*.cs -> GP-Split-VPN.exe using built-in .NET 4.8 csc.exe
├── build-portable.ps1      # Compiles & packages GP-Split-VPN-Portable.zip (with bin/x64 + bin/arm64, leak-checked)
├── gp-split-vpn.json.example  # Sample config schema (no real secrets)
├── README.md               # End-user & developer documentation
├── README.txt              # Plaintext guide embedded inside portable ZIP
├── AGENTS.md               # This file (AI agent instructions)
└── LICENSE                 # MIT License for this GUI wrapper
```

---

## 2. Hard Compiler & Runtime Constraints (CRITICAL)

1. **C# 5 Syntax ONLY (`csc.exe` 14.8 / .NET Framework 4.8):**
   - `build.ps1` compiles with Windows' built-in `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` so users need **zero Visual Studio / SDK / NuGet dependencies**.
   - **DO NOT use C# 6+ syntax**: no string interpolation (`$"..."`), no null-conditional (`?.`), no expression-bodied members (`=>`), no `out var`, no `nameof(...)`, no `using var`, no pattern matching. Use `string.Format(...)`, explicit `null` checks, and classic `delegate(...) { ... }`.
2. **AnyCPU (`MSIL`) Target + Native Architecture Detection:**
   - The compiled `GP-Split-VPN.exe` is `/platform:anycpu` and runs on both Windows x64 and Windows ARM64.
   - `NetworkManager.GetNativeOsArch()` uses P/Invoke `IsWow64Process2` to detect the **native OS kernel architecture** (`0xAA64` = `arm64`, `0x8664` = `x64`). Do **not** replace this with `Environment.Is64BitProcess`, because `wintun.dll` MUST match the native OS kernel even under emulation.
3. **Zero Third-Party .NET Packages:**
   - Only references built-in `.NET Framework 4.8` assemblies (`System`, `System.Core`, `System.Drawing`, `System.Windows.Forms`, `System.Net.Http`, `System.Security`, `System.Web.Extensions`).

---

## 3. Critical Invariants (Do Not Regress!)

These bugs were previously discovered and fixed; preserve every invariant below:

1. **`gpclient.exe` writes operational logs to `STDERR`, not `STDOUT`:**
   - `VpnController.cs` MUST route **both** `StandardOutput` and `StandardError` into the unified `handleLine` parser after `StripAnsi()`. Breaking this causes the UI to stay stuck on `Connecting...` and never apply split routes.
2. **Standalone PCs without GP Connect installed need runtime directories & registry parent:**
   - Before spawning `gpclient.exe`, `NetworkManager.EnsureGpClientRuntimeEnvironment()` creates:
     - `C:\ProgramData\GP Connect\Private` (for `system-tunnel.lock`; missing this causes `os error 3: The system cannot find the path specified`)
     - `%LOCALAPPDATA%\GP Connect\gpclient` (for `cookie.bin`)
     - `HKLM\SOFTWARE\GP Connect` + volatile subkey `NetworkRecovery`
   - Portable bundle layout MUST keep `gpclient.exe` inside `bin\<arch>\cli\gpclient.exe` with `gpauth.exe`, `gp-posture.exe`, `build-info.json`, and `VCRUNTIME140.dll` in `bin\<arch>\`. `VpnController.cs` also sets `WorkingDirectory` to `bin\<arch>\cli\` and `GP_AUTH_BINARY` to `bin\<arch>\gpauth.exe`.
3. **System Tray Minimize/Restore (No `ShowInTaskbar` toggling!):**
   - Never mutate `Form.ShowInTaskbar` inside `MinimizeToTray()` / `RestoreFromTray()`. Toggling `ShowInTaskbar` triggers WinForms `RecreateHandle()` while minimized, causing infinite `OnResize` recursion / stack overflow (`STATUS_GUARD_PAGE_VIOLATION`).
   - Keep `Hide()` / `Show()` + `_handlingTrayTransition` re-entrancy guard + `BeginInvoke(new Action(MinimizeToTray))`.
4. **Single-Instance + Wake-From-Tray:**
   - `Program.cs` enforces single-instance via `Mutex("Local\\GPSplitVPN_SingleInstance_v1")` and wakes an existing (even tray-hidden) instance via `EventWaitHandle("Local\\GPSplitVPN_ShowWindowEvent_v1")` + `AllowSetForegroundWindow(-1)`. Keep `GC.KeepAlive(singleInstanceMutex)` and `--self-test` bypass intact.
5. **High-DPI Layout (PerMonitorV2):**
   - `MainForm.cs` uses `TableLayoutPanel` / `FlowLayoutPanel` + `AutoScaleMode.Font` + `FitWindowHeightToLoginTab()` in `OnLoad`. Avoid hardcoded `Point(x, y)` coordinates or nested `AutoScroll` wrappers on the Login tab.
6. **NRPT Wildcard Cleanup:**
   - `NetworkManager.CleanupGpNrpt()` removes GP Connect's wildcard `.` NRPT rules via encoded PowerShell commands so direct traffic DNS is not hijacked.

---

## 4. Build, Test, and Packaging Commands

```powershell
# 1. Build GUI executable only (~112 KB)
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 2. Run built-in 6-suite automated self-test (parser, DPAPI, SAML HTML, STDERR connect, MaxRetries)
.\GP-Split-VPN.exe --self-test
Get-Content .\selftest_result.txt

# 3. Build portable ZIP (requires bin\x64\ and bin\arm64\ populated from GlobalProtect-openconnect)
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-portable.ps1
```

---

## 5. Security & Privacy Rules for Contributors / AI Agents

- **NEVER** commit `gp-split-vpn.json`, `cookie.bin`, passwords, tokens, corporate portal hostnames, corporate gateways, or internal IP addresses.
- Always use RFC 1918 / RFC 5737 / RFC 2606 placeholders in defaults, tests, and docs (`vpn.example.com`, `gw.example.com`, `10.0.0.10`, `203.0.113.10`, `user@example.com`).
- `build-portable.ps1` includes an automated leak check that aborts packaging if `gp-split-vpn.json` or `cookie.bin` is present in the staging directory. Do not disable it.

---

## 6. Common Customization Recipes

- **Customizing SAML / IdP form handling:** Edit `SamlAuth.PerformHeadlessSaml()` in `src/SamlAuth.cs`. Note the credential lockout guard (`submittedCredentials` flag) that immediately aborts with `AuthCredentialException` if credentials are rejected once — preserve this guard so user accounts are never locked by retries.
- **Setting private org defaults on a private fork:** Update `AppConfig.DefaultPortal`, `AppConfig.DefaultGateway`, and `AppConfig.CreateDefault()` in `src/Models.cs`.
- **Adding new route/network behavior:** Edit `NetworkManager.ApplyWhitelistRoutes()` in `src/NetworkManager.cs` (uses `route.exe` / `netsh` / PowerShell NRPT cleanup).
