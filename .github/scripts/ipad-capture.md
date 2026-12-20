# iPad capture

Run **Actions → iPad Screen Capture → Run workflow**. The job builds the selected
commit for a fresh 13-inch iPad simulator (Air M4 preferred, portrait, English).
It does not sign, archive, publish, deploy to TestFlight, or update store metadata.

Download the `goodpixel-ipad-capture-<run number>` artifact from the run summary:
- `screenshots/`: native-resolution PNGs of the main tabs, gameplay and completion,
  creation steps, settings and their subpages, and common sheets.
- `gameplay.mov`: H.264 recording starting on Discover, selecting a bundled puzzle
  and playing for approximately 30 seconds. The script colors matching numbered cells
  using the bundled package data, through real simulator touch events.
- `capture-report.json`: captured screenshot names and any errors.
- Appium logs and diagnostic screenshots/XML when a screen cannot be reached.

The fresh simulator is deleted after the run. No personal photos are used: the
photo picker is seeded with project-owned bundled artwork. Backup restore is
reviewed, not merged. Destructive confirmations are cancelled. OS-only permission
prompts, every possible error/empty state, and every permutation of filter/theme/
device orientation are not exhaustively captured. The workflow reports failures
rather than creating mock screenshots or silently claiming full coverage.

The runner requires Xcode matching the installed .NET MAUI workload, an installed
iPadOS simulator runtime, and Appium's XCUITest driver. This is a UI capture job,
not an App Store submission or a substitute for physical-device testing.
