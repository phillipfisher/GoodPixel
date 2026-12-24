# Windows desktop

Good Pixel runs natively on Windows 10 (1809, build 17763) and Windows 11 through the same shared MAUI project as iOS and Android, using the WinUI 3 / Windows App SDK head (`net11.0-windows10.0.19041.0`). The Windows target is added automatically only when building on a Windows host; Mac and Linux builds are unaffected.

## Prerequisites
- Windows 10/11, the SDK pinned in `global.json`, and `dotnet workload install maui-windows`.
- Nothing is required on the end user's machine: distributions are self-contained (.NET runtime and Windows App SDK included).

## Build, run, package
```powershell
# Debug build/run
dotnet build src\GoodPixel.App -f net11.0-windows10.0.19041.0
dotnet run --project src\GoodPixel.App -f net11.0-windows10.0.19041.0

# Self-contained unpackaged distribution (zip the output folder); use win-arm64 for ARM64
dotnet publish src\GoodPixel.App -f net11.0-windows10.0.19041.0 -c Release -r win-x64 -o artifacts\win-x64

# Unsigned MSIX (Store-ready package; the Store signs it)
dotnet publish src\GoodPixel.App -f net11.0-windows10.0.19041.0 -c Release -r win-x64 `
  -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false `
  "-p:AppxPackageDir=$PWD\artifacts\msix-x64\"
```
The version comes from `ApplicationDisplayVersion` (package version `1.0.2.0` for `1.0.2`). The same icon and branding as the other platforms are used.

## Tests
`dotnet test tests\<Project>` for each project under `tests/` (same as CI). Desktop input, zoom/pan transforms and layout live in `GoodPixel.Core` (`DesktopPointerRouter`, `PlayLayout`) and are covered by `DesktopInputTests`.

## GitHub Actions
`.github/workflows/windows.yml` (manual `workflow_dispatch` and relevant pull requests) runs the library tests on `windows-latest`, installs the MAUI Windows workload, and for x64 and ARM64 produces: a zipped unpackaged build, an unsigned MSIX, and a self-signed test MSIX plus its `.cer` (install the certificate to Trusted People to sideload). Binary logs are uploaded as diagnostics. It never publishes to the Microsoft Store. The iOS workflows are untouched.

## Controls
| Action | Input |
|---|---|
| Color a pixel | Left click |
| Color many pixels | Left click and drag |
| Zoom at cursor | Mouse wheel (trackpad pinch arrives as Ctrl+wheel) |
| Zoom about the centre | `+` / `−` buttons at the top right of the canvas |
| Pan | Right or middle button drag |
| Find next uncolored pixel | Triple-click a palette color |
| Change palette page | Drag the palette left/right with the left button (or click the gear / page dots) |
| Touch / pen | Same gestures as mobile (tap, drag, pinch, two-finger pan) |
| Pan / zoom / select color / leave | Arrow keys / `+` `-` / `1`–`9` / Esc |
| Full screen | F11 or Alt+Enter (Esc exits) |

The window is resizable (minimum 480×600 DIPs, DPI-aware), per-monitor DPI aware, and the play screen switches to a side palette in landscape windows (`PlayLayout`).

## Platform services
- Files: native `FileSavePicker`/file picker for import, export, backup and Save to Photos (Save-As PNG on Windows).
- Data: packaged builds use the package's local app data; unpackaged builds use `%LOCALAPPDATA%`. Crash logs stay local in `%LOCALAPPDATA%\GoodPixel\logs`.
- Sound: `MediaPlayer`; haptics are a silent no-op. Reduced motion follows the Windows animation setting.
- `.goodpixel` files can be opened via file association (MSIX) or as a command-line argument.

## Verification status
**Automated (executed):** all test projects pass; Windows x64 build, Android build, x64/ARM64 unpackaged publish and x64 MSIX build succeed locally; the x64 exe starts, shows its window and idles at ~0% CPU.

**Not verified; needs manual Windows testing:** real mouse/touch/trackpad play (paint-drag, wheel zoom, pan, triple-click), file dialogs, audio, high-DPI and multi-monitor, full-screen, MSIX installation, running the ARM64 build on ARM hardware, performance with the largest puzzles, and the GitHub workflow itself (not yet dispatched). The iOS target cannot be built on Windows and was not rebuilt.

## Known limitations
- **MSIX builds cannot start a game.** Good Family's shared players need the normal `%LOCALAPPDATA%` folder, and MSIX gives each package a private copy, so the shared store refuses to open there. Use the unpackaged build. The workflow still produces the MSIX files.
- Two-finger trackpad scrolling zooms (it is delivered as wheel input).
- Share on unpackaged builds may be unavailable; use Save As instead.
- The unpackaged folder is large (runtime, localization folders, symbols); ship it zipped.
