# Good Pixel — Copilot implementation package
**Product owner:** Phillip Fisher • **Brief:** December 15, 2026 • **Target:** iPhone/iPad and Android phones/tablets

Good Pixel is a free, family-friendly pixel color-by-number game. It is a real mobile product, not a prototype, clone, or monetized service. This package is the implementation brief and contains design references and five playable cow-themed starter puzzle packages.

## Start here
1. Extract this entire archive into the root of a new or existing Good Pixel repository (preserve the hidden .github directory).
2. Open the repository in GitHub Copilot Agent mode. Ensure the agent can edit files, execute builds/tests, and inspect the repository.
3. Give Copilot the text in **START-COPILOT.md**. The persistent instructions are in **.github/copilot-instructions.md**.
4. Answer its single consolidated set of questions and approve its implementation plan. After approval it must work continuously until the agreed definition of done or a truly external blocker.

## Files
- **docs/01-product.md** — product scope, rules, defaults, difficulty, feedback.
- **docs/02-ux.md** — screens, routes, visual rules and design reference map.
- **docs/03-format.md** — open immutable puzzle, progress and backup formats.
- **docs/04-arweave.md** — original Arweave distribution design. **Superseded:** official content now moves to a GitHub content repository (see below).
- **docs/05-architecture.md** — MAUI/SkiaSharp, persistence, rendering, imports, platform integration and performance.
- **docs/06-implementation-plan.md** — phased execution with no later approval gates, testing and definition of done.
- **docs/07-release.md** — accessibility, privacy, quality, distribution and final report.
- **design/** — approved visual references and additional proposed boards; no mockup text overrides the specification.
- **assets/brand/** — approved logo, two app-icon concepts (first is default art direction, alternatives optional).
- **assets/puzzles/** — five original starter .goodpixel fixtures.

## Implementation
- **IMPLEMENTATION-STATUS.md** — what is built and verified, deviations, external blockers.
- **docs/BUILD.md** — toolchain, tests, Android/iOS build and signing, CI, release checklist.
- **.github/GoodPixel.Generator.Copilot.md** — brief for the GitHub-hosted content pipeline and puzzle generator.
- **docs/generator/** — the `goodpixel` CLI (generate, validate, inspect, preview, batch, inventory, duplicates, stage, submit, check-content), agent workflow, content-repository template with CI, JSON schemas, samples, and the app hand-off from Arweave to GitHub ([APP-INTEGRATION.md](docs/generator/APP-INTEGRATION.md)).
- **docs/arweave-implementation.md** — the app's current Arweave sync (disabled until configured; to be replaced by GitHub discovery).
- **PRIVACY.md**, **THIRD-PARTY-NOTICES.md** — store-ready privacy policy and license notices.
- **src/** (Core, Formats, Storage, Content, Imaging, App, Generator, Generator.Cli) and **tests/**.

The app is now implemented from this specification; see IMPLEMENTATION-STATUS.md. The supplied design boards are design references rather than screenshots of real app behavior. Art on the boards is illustrative; ship only rights-cleared actual image packages. Official puzzles are produced with the `goodpixel` generator and published by reviewed pull requests to the GitHub content repository; see docs/generator/README.md.
