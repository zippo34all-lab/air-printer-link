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

Current release target: `0.2.3` (mDNS reliability, correct copy handling, and bounded print-pipeline memory).

mDNS reliability:

- `MdnsHostedService` refreshes managed advertisements every minute and recreates the managed
  responder every ten refreshes so a silently stopped receive loop cannot leave printers invisible
  indefinitely.
- Failed advertise/refresh operations trigger immediate advertiser replacement.
- Managed Makaretu cleanup explicitly releases its private unicast clients and detaches the package's
  static `NetworkChange.NetworkAddressChanged` subscription. This is intentionally tied to the
  currently pinned Makaretu 0.27 implementation and must be reviewed if that package is upgraded.
- Bonjour fallback monitors its `dns-sd` child processes, re-registers exited processes, and drains
  redirected output so the processes cannot block on full pipes.

Copies and collation:

- IPP `copies` is parsed for `Print-Job` and `Create-Job` (with `Send-Document` as a fallback when
  `Create-Job` omitted it), normalized to `1..99`, stored in `PrintJobInfo`, and returned in job responses.
- `SpoolPrinter.PlanCopies` fixes driver copies at 1 and replays the document as complete
  software-collated copy passes, so shared/legacy drivers that ignore `dmCopies` cannot drop or
  multiply copies.
- Printer capabilities advertise `multiple-document-handling-supported` with
  `separate-documents-collated-copies`, `separate-documents-uncollated-copies`, and `single-document`
  (default collated). CUPS `ipp` backend clients (macOS AirPrint, Linux) reset `copies` to 1 and
  omit the attribute when the collated/uncollated value they need is missing.
- AirPrint TXT advertises `Copies=T` and `Collate=T`.
- Cancelling a job interrupts waits, rendering, and software copy passes between pages.

Memory and resource bounds:

- `WindowsPrintProcessor` serializes render/spool pipelines so multiple large jobs cannot rasterize
  concurrently inside one service process.
- PDF, URF, and PWG Raster pages are decoded lazily and disposed after the printer consumes each page;
  the service no longer keeps every page bitmap for a document in a `List<Bitmap>`.
- PDF input is opened as a stream instead of first duplicating it with `ReadAllBytes`; image and raster
  decoders also use bounded streaming paths and enforce per-page pixel limits.
- IPP request bodies are capped at 512 MiB. Chunked bodies spill to a temporary file before a final
  exact-size allocation, and large uploads are serialized.
- `JobStore` removes completed document files, cleans orphaned numeric job directories on startup,
  bounds retained job history, makes `Close-Job` single-flight, and cleans per-job IPP format state.
- IPC push notifications coalesce `jobs`, `status`, and `log` updates per client instead of allowing
  an unbounded queue.
- The service uses workstation GC (`ServerGarbageCollection=false`) to avoid server-GC heap overhead
  for this desktop/service workload.

Release validation for this change set:

- Core test suite: 55 passed.
- Full Release solution build succeeds.
- JSX files parse successfully with the bundled Babel runtime.
- The known non-fatal `MSB3277` warning about `WindowsBase` via WebView2 WPF references remains.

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
- Job copy counts flow through both direct `Print-Job` and staged `Create-Job` / `Send-Document`.
- Word/Docs/WPS on Android generally render documents to PDF or raster before submitting to IPP. The service does not need to accept raw `.docx` for normal mobile printing.

mDNS:

- Default mechanism is managed Makaretu mDNS.
- Bonjour fallback shells out to `dns-sd`.
- Managed mDNS advertises only physical LAN IPv4 interfaces; VPN/virtual adapters are intentionally filtered.
- Managed mDNS advertises `_ipp._tcp` with explicit `_universal._sub._ipp._tcp` and `_print._sub._ipp._tcp` PTRs, plus `_printer._tcp` port `0`.
- Bonjour fallback registers `_ipp._tcp,_universal,_print` and `_printer._tcp`.
- Managed mDNS sanitizes non-ASCII names; Bonjour keeps UTF-8.
- Managed advertisements are health-checked every minute and the responder is periodically recycled.

Printing:

- `WindowsPrintProcessor` detects PDF, URF, PWG Raster, JPEG, PNG and runs one render/spool pipeline at a time.
- PDF uses `Windows.Data.Pdf`.
- URF uses the local `UrfDecoder`.
- PWG Raster uses the local `PwgRasterDecoder`.
- Images use `System.Drawing`.
- `SpoolPrinter` consumes and disposes rendered pages lazily through `PrintDocument`.
- Native driver copies are preferred; complete software-collated passes are the fallback.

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

- Validate `0.2.3` on real iOS/Android clients and multiple printer drivers, especially copy/collation
  behavior and printer visibility across network changes and long uptime.
- Monitor transient working-set peaks for 600 DPI jobs. The pipeline is now bounded by page rather
  than document count, but a single high-resolution raster page can still be large.
- Improve diagnostics for firewall/service reachability from the UI.
- Consider stricter behavior for unknown IPP resource paths; currently printer resolution intentionally falls back softly.
- Resolve or suppress the WebView2/WindowsBase build warning if it becomes noisy in CI.
