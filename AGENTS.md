# AirPrintLink Agent Context

This file is the handoff context for Codex, Claude, or any other coding agent starting work in this repository.
Read `README.md` first, then this file.

## Project Goal

Air Printer Link is a native Windows app that exposes local Windows printers to iPhone/iPad/macOS as AirPrint printers and to Android as IPP Everywhere/Mopria printers over Wi-Fi.
It is intentionally built on open standards:

- DNS-SD / Bonjour / mDNS for discovery.
- IPP for print job submission and job status.
- Windows PDF/image/raster rendering and the Windows print spooler for output.

Product language and UI text support Russian and English. The default UI language is `system`, resolved in WebView from `navigator.language` (`ru*` -> Russian, otherwise English).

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

Latest known commit at handoff: `003f7f2 Add Android printing and UI localization`.

That commit includes the first Android / IPP Everywhere compatibility iteration and UI localization:

- Added `DocumentFormatPolicy` as the single source of truth for advertised/accepted document formats.
- PDF/JPEG/PNG follow settings; URF is always enabled because iOS uses it as an AirPrint capability signal.
- `image/pwg-raster` is now implemented and always enabled because Android / IPP Everywhere clients commonly require it.
- DNS-SD TXT and IPP `document-format-supported` now use the same policy.
- Added `PwgRasterDecoder` for the common PWG Raster subset (`RaS2` compressed / `RaS3` raw, chunked 8-bit sRGB/RGB/gray).
- mDNS now advertises `_ipp._tcp` with AirPrint `_universal` and IPP Everywhere `_print` subtypes, plus `_printer._tcp` on port `0`.
- IPP capabilities now include `ipp-everywhere`, PWG Raster attributes, `Close-Job`, and `Cancel-My-Jobs`.
- IPP `PrintJob` and `SendDocument` reject disabled/unsupported formats with `client-error-document-format-not-supported` (`0x040A`).
- Existing jobs rejected in `SendDocument` are marked failed with an error message visible in the UI.
- Job progress now flows through `JobStore` events to the UI.
- Settings UI shows URF as a locked AirPrint-required format and PWG Raster as a locked Android-required format.
- Added `Settings.Language` (`system`, `ru`, `en`) and a UI language selector.
- About / printer copy now mentions iPhone, iPad, macOS, and Android.

Current uncommitted state after portable build work:

- `scripts/build-portable.ps1` was added to produce a self-contained portable ZIP.
- `src/AirPrintLink.App/webui/version.json` was stamped to build `2026.06.10-2`.
- Portable output currently exists under `dist/AirPrinterLink-portable-0.2.0-2026.06.10-2-win-x64/` and `.zip`.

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

Portable ZIP:

```powershell
scripts\build-portable.ps1 -Configuration Release -Runtime win-x64 -Port 631
```

Portable output includes `App`, `Service`, `Start-Service.ps1`, `Start-App.ps1`, `Start-Portable.ps1`, and `README-portable.txt`.
Portable mode does not install a Windows service; the service runs in a console window and must stay open while printing.

## Build/Test Gotchas

A `.gitignore` is in place and `bin/`, `obj/`, and `dist/` are no longer tracked, so ordinary
build/test commands keep the working tree clean. The one remaining hazard: a service instance run
from a console (or the installed Windows service) locks the assemblies under
`src/AirPrintLink.Service/bin/...`, which makes an in-place Debug build fail to copy them.

When that happens, or to verify without touching the running process, copy the repo to a temp folder
while excluding `.git`, `bin`, `obj`, and `dist`, then build/test there.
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
- `ConfigStore` normalizes config and currently forces `Settings.Formats.Urf = true`, `Settings.Formats.PwgRaster = true`, and `Settings.Language` to `system` / `ru` / `en`.

IPC:

- Named pipe: `\\.\pipe\AirPrintLink`.
- IPC is newline-delimited JSON.
- Request methods live in `AirPrintLink.Core.Ipc.IpcMethods`.
- UI push events are `jobs`, `status`, and `log`.

IPP:

- Kestrel accepts binary IPP POSTs on the configured port.
- Main handler: `IppServer.HandleAsync`.
- Printer capabilities are filled by `IppPrinterAttributes.Fill`.
- Keep AirPrint / IPP Everywhere capability claims aligned with actual processing support.
- Android clients may use `Create-Job` -> `Send-Document` -> `Close-Job`; `IppServer` keeps per-job document format state for that flow.
- Word/Docs/WPS on Android generally render documents to PDF or raster before submitting to IPP. The service does not need to accept raw `.docx` for normal mobile printing.

mDNS:

- Default mechanism is managed Makaretu mDNS.
- Bonjour fallback shells out to `dns-sd`.
- Managed mDNS advertises only physical LAN IPv4 interfaces; VPN/virtual adapters are intentionally filtered.
- Managed mDNS advertises `_ipp._tcp` with explicit `_universal._sub._ipp._tcp` and `_print._sub._ipp._tcp` PTRs, plus `_printer._tcp` port `0`.
- Bonjour fallback registers `_ipp._tcp,_universal,_print` and `_printer._tcp`.
- Managed mDNS sanitizes non-ASCII names; Bonjour keeps UTF-8.

Printing:

- `WindowsPrintProcessor` detects PDF, URF, PWG Raster, JPEG, PNG and renders to bitmaps.
- PDF uses `Windows.Data.Pdf`.
- URF uses the local `UrfDecoder`.
- PWG Raster uses the local `PwgRasterDecoder`.
- Images use `System.Drawing`.
- `SpoolPrinter` sends rendered pages to a Windows printer via `PrintDocument`.

UI:

- Web UI is offline and loaded as local files through WebView2 virtual host `https://app.local/index.html`.
- There is no frontend package manager/bundler in the app.
- Edit `app.jsx`, `views.jsx`, `components.jsx`, and `styles.css` directly.
- After editing JSX, run a quick Babel parse check because C# build does not validate JSX syntax:
  ```powershell
  @'
  const fs = require('fs');
  const path = require('path');
  const Babel = require('./src/AirPrintLink.App/webui/vendor/babel.min.js');
  for (const file of ['components.jsx', 'views.jsx', 'app.jsx']) {
    Babel.transform(fs.readFileSync(path.join('src/AirPrintLink.App/webui', file), 'utf8'), { presets: ['react'], filename: file });
    console.log(file + ' ok');
  }
  '@ | node -
  ```
- UI state is synced via `window.bridge` to the WinForms host and then named pipe IPC.

## Product/Implementation Constraints

- URF must remain present and non-empty in AirPrint TXT and IPP capabilities, or iOS may stop listing the printer.
- PWG Raster must remain present for Android / IPP Everywhere visibility and printing.
- Do not advertise document formats that the print pipeline cannot decode.
- Be conservative around unknown IPP behavior; iOS/CUPS can be strict about response encoding and content length.
- Avoid changing printer resolution/media/URF attributes casually; they affect iOS print-sheet compatibility.
- Physical LAN interface filtering is intentional. Do not reintroduce VPN/virtual addresses into mDNS advertisements without a clear user setting.
- Keep UI copy localized through the current `VIEW_I18N` / `I18N` dictionaries when touching visible text.

## Good Next Work

- Repository hygiene: `.gitignore` is in place and `bin/`, `obj/`, `dist/` are untracked (done).
- Version hygiene: align `Directory.Build.props`, README examples, `build-msi.ps1`, and MSI output naming around the current product version.
- Improve diagnostics for firewall/service reachability from the UI.
- Consider stricter behavior for unknown IPP resource paths; currently printer resolution intentionally falls back softly.
- Resolve or suppress the WebView2/WindowsBase build warning if it becomes noisy in CI.
- Decide whether to commit portable packaging (`scripts/build-portable.ps1`) and the stamped `version.json`, or regenerate/revert build stamp before the next source commit.
