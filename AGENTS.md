# AirPrintLink Agent Context

This file is the handoff context for Codex, Claude, or any other coding agent starting work in this repository.
Read `README.md` first, then this file.

## Project Goal

Air Printer Link is a native Windows app that exposes local Windows printers to iPhone/iPad as AirPrint printers over Wi-Fi.
It is intentionally built on open standards:

- DNS-SD / Bonjour / mDNS for discovery.
- IPP for print job submission and job status.
- Windows PDF/image/raster rendering and the Windows print spooler for output.

Product language and UI text are mostly Russian.

## Repository Shape

- `src/AirPrintLink.Core` contains almost all domain logic:
  IPP codec/server, AirPrint TXT records, mDNS advertisers, printer registry, config, IPC contracts, job store, render/spool pipeline, network filtering.
- `src/AirPrintLink.Service` is the Windows service host:
  Kestrel IPP endpoint, mDNS hosted service, named-pipe IPC server, log forwarding.
- `src/AirPrintLink.App` is the tray/window app:
  WinForms host, WebView2 shell, tray menu, IPC client, autostart registry helper.
- `src/AirPrintLink.App/webui` is the offline React UI loaded directly by WebView2:
  local React/Babel/vendor files, no bundler.
- `tests/AirPrintLink.Core.Tests` covers Core protocols and print pipeline behavior.
- `scripts` and `installer` contain publish/install/MSI tooling.
- `design/airbridge` is a design handoff/prototype. It is useful for intent, but the real app is already under `src/AirPrintLink.App/webui`.

## Current Important State

Latest known commit at handoff: `cb9641d Improve AirPrint format handling`.

That commit implemented the first reliability iteration:

- Added `DocumentFormatPolicy` as the single source of truth for advertised/accepted document formats.
- PDF/JPEG/PNG follow settings; URF is always enabled because iOS uses it as an AirPrint capability signal.
- DNS-SD TXT and IPP `document-format-supported` now use the same policy.
- `image/pwg-raster` is not advertised until a decoder exists.
- IPP `PrintJob` and `SendDocument` reject disabled/unsupported formats with `client-error-document-format-not-supported` (`0x040A`).
- Existing jobs rejected in `SendDocument` are marked failed with an error message visible in the UI.
- Job progress now flows through `JobStore` events to the UI.
- Settings UI shows URF as a locked AirPrint-required format.

## Commands

Development build:

```powershell
dotnet build AirPrintLink.sln -c Debug
```

Core tests:

```powershell
dotnet test tests/AirPrintLink.Core.Tests
```

Dev service on a non-standard port:

```powershell
scripts\dev-firewall.ps1 -Port 6310
$env:AIRPRINTLINK_PORT = '6310'
dotnet run --project src/AirPrintLink.Service
```

Tray app:

```powershell
dotnet run --project src/AirPrintLink.App
```

Publish/MSI:

```powershell
scripts\publish.ps1
scripts\build-msi.ps1
```

## Build/Test Gotchas

This repository currently tracks many generated artifacts under `bin/`, `obj/`, and `dist/`, and there is no `.gitignore`.
Be careful with normal build/test commands in the real working tree because they can modify tracked artifacts.

When verifying without artifact churn, prefer copying the repo to a temp folder while excluding `.git`, `bin`, `obj`, and `dist`, then build/test there.
Example:

```powershell
$tmp = Join-Path $env:TEMP ('aplink_src_' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
robocopy . $tmp /E /XD .git bin obj dist /NFL /NDL /NJH /NJS /NP | Out-Null
dotnet test (Join-Path $tmp 'tests\AirPrintLink.Core.Tests\AirPrintLink.Core.Tests.csproj') --nologo
Remove-Item -LiteralPath $tmp -Recurse -Force
```

Full solution build in a temp copy is also useful after changing shared signatures:

```powershell
dotnet build (Join-Path $tmp 'AirPrintLink.sln') -c Debug --nologo
```

Known current warning: solution build may emit `MSB3277` about `WindowsBase` version conflicts via WebView2 WPF references. It is pre-existing and not currently fatal.

## Architecture Notes

Configuration:

- Machine-wide config: `%ProgramData%\AirPrintLink\config.json`.
- `ConfigStore` normalizes config and currently forces `Settings.Formats.Urf = true`.

IPC:

- Named pipe: `\\.\pipe\AirPrintLink`.
- IPC is newline-delimited JSON.
- Request methods live in `AirPrintLink.Core.Ipc.IpcMethods`.
- UI push events are `jobs`, `status`, and `log`.

IPP:

- Kestrel accepts binary IPP POSTs on the configured port.
- Main handler: `IppServer.HandleAsync`.
- Printer capabilities are filled by `IppPrinterAttributes.Fill`.
- Keep AirPrint capability claims aligned with actual processing support.

mDNS:

- Default mechanism is managed Makaretu mDNS.
- Bonjour fallback shells out to `dns-sd`.
- Managed mDNS advertises only physical LAN IPv4 interfaces; VPN/virtual adapters are intentionally filtered.
- Managed mDNS sanitizes non-ASCII names; Bonjour keeps UTF-8.

Printing:

- `WindowsPrintProcessor` detects PDF, URF, JPEG, PNG and renders to bitmaps.
- PDF uses `Windows.Data.Pdf`.
- URF uses the local `UrfDecoder`.
- Images use `System.Drawing`.
- `SpoolPrinter` sends rendered pages to a Windows printer via `PrintDocument`.

UI:

- Web UI is offline and loaded as local files through WebView2 virtual host `https://app.local/index.html`.
- There is no frontend package manager/bundler in the app.
- Edit `app.jsx`, `views.jsx`, `components.jsx`, and `styles.css` directly.
- UI state is synced via `window.bridge` to the WinForms host and then named pipe IPC.

## Product/Implementation Constraints

- URF must remain present and non-empty in AirPrint TXT and IPP capabilities, or iOS may stop listing the printer.
- Do not advertise document formats that the print pipeline cannot decode.
- Be conservative around unknown IPP behavior; iOS/CUPS can be strict about response encoding and content length.
- Avoid changing printer resolution/media/URF attributes casually; they affect iOS print-sheet compatibility.
- Physical LAN interface filtering is intentional. Do not reintroduce VPN/virtual addresses into mDNS advertisements without a clear user setting.
- Keep UI copy Russian unless the surrounding view is already English.

## Good Next Work

- Repository hygiene: add `.gitignore`, stop tracking `bin/`, `obj/`, and likely `dist/` artifacts if the project owner agrees.
- Version hygiene: align `Directory.Build.props`, README examples, `build-msi.ps1`, and MSI output naming around the current product version.
- Add a real `image/pwg-raster` decoder only if you plan to advertise `image/pwg-raster`.
- Improve diagnostics for firewall/service reachability from the UI.
- Consider stricter behavior for unknown IPP resource paths; currently printer resolution intentionally falls back softly.
- Resolve or suppress the WebView2/WindowsBase build warning if it becomes noisy in CI.
