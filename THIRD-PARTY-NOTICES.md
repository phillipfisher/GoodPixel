# Third-party notices

Good Pixel is licensed under the GNU Affero General Public License v3.0 (see `LICENSE`). Copyright © 2026 Phillip Fisher.

The shipped app includes these third-party components, with pinned versions in `Directory.Packages.props`:

| Component | Version | License | Copyright |
|---|---|---|---|
| .NET runtime and base class libraries | 11.0 | MIT | © .NET Foundation and Contributors |
| .NET MAUI (Microsoft.Maui.Controls) | 11.0.20 | MIT | © .NET Foundation and Contributors |
| Microsoft.Extensions.Logging.Debug | 11.0.1 | MIT | © .NET Foundation and Contributors |
| SkiaSharp, SkiaSharp.Views.Maui.Controls | 4.159.0 | MIT | © Microsoft Corporation, © Xamarin Inc. |
| Skia (native, via SkiaSharp) | bundled | BSD 3-Clause | © Google LLC |
| Skia's bundled libraries: libpng, zlib, libjpeg-turbo, libwebp, FreeType, expat, HarfBuzz | bundled | libpng / zlib / IJG + BSD / BSD / FTL / MIT / MIT | respective authors |
| AndroidX / Google Material libraries (pulled in by .NET MAUI on Android) | as resolved by MAUI 11.0.20 | Apache 2.0 | © The Android Open Source Project / Google LLC |

The `goodpixel` generator CLI (a developer tool, not shipped in the app) additionally uses System.CommandLine 3.0.1 (MIT, © .NET Foundation and Contributors) and SkiaSharp.NativeAssets.Linux.NoDependencies 4.159.0 (MIT) with the Skia components above.

The following are used for tests only and are not shipped: xUnit v3 4.0.4 (Apache 2.0), xunit.runner.visualstudio 4.0.2 (Apache 2.0), Microsoft.NET.Test.Sdk 18.13.0 (MIT).

## Original assets
- The Good Pixel logo and app icon concepts are in `assets/brand/` and were supplied by the product owner. The app icon (`src/GoodPixel.App/Resources/AppIcon/`) and splash screen are vector re-drawings derived from icon concept 1 (flat glow).
- The five starter puzzles in `assets/puzzles/` were generated from a Highland-cow-themed image supplied by the owner with the product brief. They ship unmodified.
- Interface icons are original vector path data in `src/GoodPixel.App/Infrastructure/Icons.cs`.
- Sound effects are synthesised at runtime (`src/GoodPixel.Core/Feedback/ToneSynth.cs`). No audio files are bundled.
- No third-party fonts are bundled; the app uses the platform system font.
- The generator samples in `docs/generator/samples/` (art, packages, previews) are original procedural artwork drawn by `docs/generator/samples/tools/draw-sample-art.cs`.
- The design references in `design/` are visual guides only and are not shipped in the app.
