# Good Pixel repository instructions

Read README.md and docs/01-product.md through docs/07-release.md; START-COPILOT.md defines the single-approval workflow. Treat the written product decisions as authoritative. The designs are visual guides; never copy external game assets or recreate a proprietary interface.

- One approval gate at the start: consolidated questions, proposed plan, owner approval. After that, build, test, fix, document and deliver autonomously, not with per-phase approval prompts.
- Implement a native C# .NET MAUI app with SkiaSharp, adaptable to iOS/iPadOS and Android, plus pure .NET libraries. No games engine or web-host dependency. Prefer current supported stable SDKs and verify package/platform compatibility from official docs during the plan.
- Completely free, all ages, offline-first, no ads, purchases, subscriptions, accounts, telemetry, analytics, trackers, social profiles, background music, hints (the owner-requested triple-tap find-a-pixel is the only exception), undo, achievements, favorites, daily puzzles, or unnecessary permissions.
- Puzzle content is immutable ZIP + JSON + PNG. Player progress is separate PNG + metadata. No embedded signature. Official content is hosted in the public GitHub content repository phillipfisher/GoodPixel.Content (see docs/04-content.md and docs/generator/). Packages are produced by the goodpixel generator, added by reviewed pull requests, never modified or deleted after publication, and withdrawn via withdrawn.json. No app server, remote user data, or credentials in the repo or app.
- Implement real features; exercise correctness, accessibility, security, performance and platform behavior. Never assert tests ran unless they ran. Record external blockers and continue everything else.
- Keep product strings in localization resources (English now); keep tests deterministic. Do not change confirmed UX or format silently. Do not introduce extra monetization or out-of-scope features.
- Keep documentation and status current. Use source control, incremental commits where available, repeatable build commands, pinned package versions, clean boundaries and defensive parsing.
