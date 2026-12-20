"""Manual, simulator-only UI capture. Uses the shipping UI, not a mock."""
import http.client
import io
import json
import os
import subprocess
import time
import urllib.request
import urllib.error
import zipfile
from pathlib import Path
from PIL import Image

OUT = Path(os.environ["CAPTURE_DIR"])
OUT.mkdir(parents=True, exist_ok=True)
SHOTS = OUT / "screenshots"
SHOTS.mkdir(exist_ok=True)
BUNDLE = "com.phillipfisher.goodpixel"
DEVICE = os.environ.get("CAPTURE_DEVICE", "ipad")
if DEVICE not in ("ipad", "iphone-duo"):
    raise ValueError("Unsupported capture device: " + DEVICE)
URL = "http://127.0.0.1:4723"
SESSION = None
UDID = None
SERVER = None
recording = None
# iPhone Duo exposes two native displays. The default (folded) app window
# is 466x678 points on primary LCD 1 (1398x2034 pixels at 3x).
# Explicitly choose it for both screenshots and video; simctl rejects an
# ambiguous multi-display capture. Do not change the single-display iPad.
DISPLAY_ARGS = ["--display=1"] if DEVICE == "iphone-duo" else []
captured = []
errors = []


def sh(*args):
    return subprocess.check_output(args, text=True).strip()


def sim(*args):
    return sh("xcrun", "simctl", *args)


def request(method, path, body=None, *, timeout=180):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(URL + path, data=data, method=method,
                                 headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as response:
            return json.load(response)["value"]
    except urllib.error.HTTPError as exc:
        raise RuntimeError(exc.read().decode()) from exc


def wd(method, path, body=None):
    return request(method, "/session/" + SESSION + path, body)


def predicate(label):
    quoted = json.dumps(label)
    return f'(label BEGINSWITH {quoted} OR name BEGINSWITH {quoted}) AND visible == 1'


def find(label=None, *, query=None, timeout=15):
    query = query or predicate(label)
    deadline = time.monotonic() + timeout
    while True:
        items = wd("POST", "/elements", {"using": "-ios predicate string", "value": query})
        if items:
            return items[0]["element-6066-11e4-a52e-4f735466cecf"]
        if time.monotonic() >= deadline:
            raise RuntimeError("Element not found: " + query)
        time.sleep(.3)


def rect(element):
    return wd("GET", "/element/" + element + "/rect")


def tap_xy(x, y):
    wd("POST", "/execute/sync", {"script": "mobile: tap", "args": [{"x": int(x), "y": int(y)}]})


def tap(label=None, *, query=None, timeout=15, wait=.6):
    el = find(label, query=query, timeout=timeout)
    r = rect(el)
    tap_xy(r["x"] + r["width"] / 2, r["y"] + r["height"] / 2)
    time.sleep(wait)
    return el


def shot(name):
    time.sleep(.45)
    sim("io", UDID, "screenshot", *DISPLAY_ARGS, str(SHOTS / (name + ".png")))
    captured.append(name)
    print("Captured:", name, flush=True)


def back():
    tap("Back")


def tab(name):
    tap(name + " tab")


def section(name, action):
    try:
        action()
    except Exception as exc:
        errors.append(f"{name}: {exc}")
        print(f"::error::{name}: {exc}", flush=True)
        try:
            (OUT / (name + "-ui.xml")).write_text(wd("GET", "/source"))
            sim("io", UDID, "screenshot", *DISPLAY_ARGS, str(OUT / (name + "-failure.png")))
        except Exception:
            pass
        # Recover to root without wiping the sandbox/progress.
        try:
            # Prefer the app's own navigation; WDA activateApp hung for
            # three minutes on the headless simulator even after launch.
            for _ in range(5):
                try:
                    find("Discover tab", timeout=2)
                    return
                except RuntimeError:
                    try:
                        tap("Back", timeout=2)
                    except RuntimeError:
                        break
            subprocess.run(["xcrun", "simctl", "terminate", UDID, BUNDLE],
                           check=False, timeout=20)
            sim("launch", UDID, BUNDLE)
            find("Discover tab", timeout=30)
        except Exception as recovery:
            errors.append(f"Recovery: {recovery}")
            raise


def dismiss_overlay():
    # iPad presents pickers as popovers without a Cancel button; fall back
    # to tapping outside the popover to dismiss it.
    for label in ("Cancel", "Close", "Done"):
        try:
            tap(label, timeout=2)
            return
        except RuntimeError:
            pass
    # Bottom sheets and dialogs sit under a scrim; tap an empty upper area.
    if DEVICE == "ipad":
        tap_xy(512, 300)
    else:
        window = wd("GET", "/window/rect")
        tap_xy(window["width"] / 2, window["height"] * .12)
    time.sleep(.6)


def tap_scroll(label, *, activate=True):
    if DEVICE == "ipad":
        return tap(label) if activate else find(label)
    # Duo's logical display is larger than the actual app content and the
    # fixed tab strip/footer clip rows. WDA may mark partially clipped rows
    # visible even when their center is outside the scroll viewport.
    import xml.etree.ElementTree as ET

    def bounds(element):
        return tuple(float(element.get(key, 0)) for key in ("x", "y", "width", "height"))

    def drag(view, up):
        x, y, w, h = bounds(view)
        # Confine the touch to the actual scroll view, not the system's
        # status strip or the non-scrolling tab bar/footer.
        x = int(x + w * .55)
        a, b = int(y + h * .78), int(y + h * .22)
        if not up:
            a, b = b, a
        wd("POST", "/execute/sync", {"script": "mobile: dragFromToForDuration",
            "args": [{"duration": .5, "fromX": x, "fromY": a, "toX": x, "toY": b}]})
        time.sleep(.7)

    for attempt in range(14):
        root = ET.fromstring(wd("GET", "/source"))
        parents = {child: parent for parent in root.iter() for child in parent}
        targets = [node for node in root.iter()
                   if any(node.get(k, "").startswith(label) for k in ("label", "name"))]
        target = next((n for n in targets if n.get("visible") == "true"), None)
        if target is None and targets:
            target = targets[0]
        view = None
        if target is not None:
            parent = parents.get(target)
            while parent is not None:
                if parent.tag == "XCUIElementTypeScrollView" and parent.get("visible") == "true":
                    view = parent
                    break
                parent = parents.get(parent)
            if view is None and target.get("visible") == "true":
                return tap(label) if activate else find(label)
        if view is None:
            views = [n for n in root.iter("XCUIElementTypeScrollView")
                     if n.get("visible") == "true"]
            if not views:
                return tap(label) if activate else find(label)
            view = max(views, key=lambda n: bounds(n)[2] * bounds(n)[3])
        x, y, w, h = bounds(view)
        if target is not None:
            tx, ty, tw, th = bounds(target)
            cy = ty + th / 2
            cx = tx + tw / 2
            if target.get("visible") == "true" and y + 12 <= cy <= y + h - 12 and x <= cx <= x + w:
                if activate:
                    tap_xy(cx, cy)
                    time.sleep(.7)
                return
            drag(view, cy > y + h / 2)
        else:
            drag(view, attempt < 7)
    raise RuntimeError("Could not scroll to an unobstructed row: " + label)


def settings_page(label, file):
    tab("Settings")
    tap_scroll(label)
    find("Back", timeout=5)  # Reject captures of a clipped row that did not navigate.
    shot(file)
    back()


def discover():
    tab("Discover")
    shot("01-discover")
    tap("Filters")
    shot("02-discover-filters")
    tap("Apply")
    tap("Sort")
    shot("03-discover-sort")
    tap("Cancel")


def pick_package():
    with zipfile.ZipFile("assets/puzzles/beginner.goodpixel") as z:
        meta = json.loads(z.read("puzzle.json"))
        art = Image.open(io.BytesIO(z.read("images/original.png"))).convert("RGBA")
    return meta, art


def choose_puzzle(meta):
    # Search narrows the library even when remote puzzles are downloaded.
    field = find(query="type == 'XCUIElementTypeTextField' AND visible == 1")
    wd("POST", "/element/" + field + "/click", {})
    wd("POST", "/element/" + field + "/value", {"text": meta["name"]})
    time.sleep(1)
    # Dismiss the search keyboard with a tap on the tab, preserving search.
    try:
        tap("Search", query="type == 'XCUIElementTypeButton' AND (name == 'Search' OR label == 'Search') AND visible == 1", timeout=2)
    except RuntimeError:
        tab("Discover")
    tap(meta["name"] + ",", timeout=30, wait=1)
    find("Puzzle canvas", timeout=45)


def points_for(art, palette, index, canvas):
    color = tuple(bytes.fromhex(palette[index].lstrip("#")))
    w, h = art.size
    # PuzzleCanvas.Viewport uses 6pt padding and initial fit zoom = 1.
    scale = min((canvas["width"] - 12) / w, (canvas["height"] - 12) / h)
    x0 = canvas["x"] + (canvas["width"] - scale * w) / 2
    y0 = canvas["y"] + (canvas["height"] - scale * h) / 2
    return [(round(x0 + (x + .5) * scale), round(y0 + (y + .5) * scale))
            for y in range(h) for x in range(w)
            if art.getpixel((x, y))[:3] == color and art.getpixel((x, y))[3] != 0]


def paint(points):
    # WDA coalesces a long W3C pointer sequence: the previous run painted
    # only ~13% of the puzzle despite sending all coordinates. Separate
    # native taps deliver a complete touch-down/up gesture for every cell.
    for x, y in points:
        tap_xy(x, y)


def stop_recording():
    global recording
    if recording is not None:
        import signal
        process = recording
        recording = None
        if process.poll() is None:
            process.send_signal(signal.SIGINT)
        code = process.wait(timeout=30)
        movie = OUT / "gameplay.mov"
        if code not in (0, -signal.SIGINT) or not movie.is_file() or not movie.stat().st_size:
            raise RuntimeError(f"Native simulator video recording failed (exit {code})")


def gameplay(meta, art):
    global recording
    tab("Discover")
    recording = subprocess.Popen(["xcrun", "simctl", "io", UDID, "recordVideo",
                                  *DISPLAY_ARGS, "--codec=h264", str(OUT / "gameplay.mov")])
    try:
        time.sleep(1)
        choose_puzzle(meta)
        canvas = rect(find("Puzzle canvas"))
        palette = meta["palette"]
        groups = [points_for(art, palette, i, canvas) for i in range(len(palette))]
        # Spread the first 30 seconds over real, correct cells. Keep progress
        # incomplete for the in-game screenshots and finish after recording.
        index = max(range(len(groups)), key=lambda i: len(groups[i]))
        tap(f"Color {index + 1},")
        # Count the gameplay interval after the puzzle opens. Native recording
        # can lose startup frames until the first simulator display update.
        deadline = time.monotonic() + 35
        remaining = list(groups[index])
        while time.monotonic() < deadline:
            if remaining:
                paint([remaining.pop(0)])
            time.sleep(min(.3, max(0, deadline - time.monotonic())))
        groups[index] = remaining
    finally:
        stop_recording()
    shot("04-gameplay")
    tap("Quick settings")
    shot("05-gameplay-quick-settings")
    tap("Quick settings")
    # Return to color page (gear toggle may be a no-op while on settings).
    try:
        find("Color 1,", timeout=2)
    except RuntimeError:
        tap("Colors, page 1")
    for i, group in enumerate(groups):
        if not group:
            continue
        tap(f"Color {i + 1},")
        paint(group)
        # Report the actual accessibility progress after each color. A
        # completed final color navigates automatically to the result page.
        try:
            el = find(f"Color {i + 1},", timeout=2)
            label = wd("GET", "/element/" + el + "/attribute/label")
            print("Native color progress:", label, flush=True)
        except RuntimeError:
            pass
    find("Done", timeout=30)
    shot("06-completed-artwork")
    tap("Done")


def artwork():
    tab("My Artwork")
    shot("07-my-artwork")
    tap("In Progress")
    shot("08-artwork-in-progress")
    tap("Completed")
    shot("09-artwork-completed")
    # The tile's "..." button is drawn on the canvas and is not in the
    # accessibility tree, so tap its position relative to the tile.
    try:
        tap("More actions", timeout=3)
    except RuntimeError:
        r = rect(find("Sunflower", timeout=10))
        tap_xy(r["x"] + r["width"] - 26, r["y"] + 29)
    shot("09a-artwork-actions")
    dismiss_overlay()
    tap("All")
    tap("Sort")
    shot("10-artwork-sort")
    dismiss_overlay()


def create():
    tab("Create")
    shot("11-create")
    tap("Choose a photo", wait=1)
    # The iOS 26 photo picker exposes thumbnails as images labelled "Photo, ...".
    # Tap a non-seed photo, retrying once if the first tap is dropped.
    photo = "type == 'XCUIElementTypeImage' AND name == 'PXGGridLayout-Info' AND visible == 1"
    find(query=photo, timeout=30)
    for attempt in range(2):
        items = wd("POST", "/elements", {"using": "-ios predicate string", "value": photo})
        el = items[1]["element-6066-11e4-a52e-4f735466cecf"] if len(items) > 1 else \
            items[0]["element-6066-11e4-a52e-4f735466cecf"]
        r = rect(el)
        tap_xy(r["x"] + r["width"] / 2, r["y"] + r["height"] / 2)
        time.sleep(1.5)
        try:
            find("Next", timeout=8)
            break
        except RuntimeError:
            try:
                tap("Add", timeout=3)
                break
            except RuntimeError:
                if attempt:
                    raise
    find("Crop area", timeout=30)
    shot("12-crop-photo")
    tap("Next")
    find("Advanced")
    shot("13-choose-difficulty")
    tap("Next")
    find("Puzzle preview:", timeout=45)
    shot("14-puzzle-preview")
    back()
    tap("Advanced")
    find("Puzzle preview:", timeout=45)
    shot("15-advanced-puzzle-preview")
    tap("Resolution")
    shot("16-resolution-picker")
    dismiss_overlay()
    tap_scroll("Color count")
    if DEVICE == "iphone-duo":
        # Confirm the actual picker opened, not a clipped row or footer.
        find("2 colors", timeout=8)
    shot("17-color-count-picker")
    dismiss_overlay()
    tap("Create Puzzle", wait=2)
    find("Puzzle canvas", timeout=45)
    shot("18-created-puzzle-gameplay")
    back()


def backup():
    tab("Settings")
    tap_scroll("Backup & Restore")
    find("Back", timeout=5)
    shot("24-backup-restore")
    tap("Export Backup")
    shot("24a-export-backup")
    tap("Save to Files", wait=2)
    try:
        tap("On My iPad" if DEVICE == "ipad" else "On My iPhone", timeout=5)
    except RuntimeError:
        pass
    tap(query="type == 'XCUIElementTypeButton' AND label == 'Save' AND visible == 1", timeout=15, wait=2)
    tap("Restore Backup", wait=2)
    try:
        tap("On My iPad" if DEVICE == "ipad" else "On My iPhone", timeout=5)
    except RuntimeError:
        pass
    try:
        tap("GoodPixel-Backup-", timeout=10, wait=2)
    except RuntimeError:
        # Backups are saved inside the app's folder on the device.
        tap("Good Pixel", timeout=10, wait=1.5)
        tap("GoodPixel-Backup-", timeout=15, wait=2)
    if DEVICE == "iphone-duo":
        # Restore review is tall on the folded display; the merge/cancel
        # controls are below the viewport. Capture both portions without
        # actually merging or changing user data.
        find("Artwork to add:", timeout=30)
        shot("24b-restore-review")
        tap_scroll("Merge Backup", activate=False)
        shot("24c-restore-review-actions")
        tap_scroll("Cancel")
    else:
        find("Merge Backup", timeout=30)
        shot("24b-restore-review")
        tap("Cancel")
    back()


def settings():
    tab("Settings")
    shot("19-settings")
    tap("Appearance")
    shot("20-appearance")
    tap("Dark.")
    shot("21-appearance-dark")
    back()
    tab("Discover")
    shot("22-discover-dark")
    tab("Settings")
    tap("Appearance")
    tap("Light.")
    back()
    for label, name in [
        ("Downloads & Content", "23-downloads-content"),
        ("My Creations", "25-my-creations"),
        ("Gameplay.", "26-gameplay-settings"),
        ("Accessibility", "27-accessibility"),
        ("Privacy.", "28-privacy"),
    ]:
        section(name, lambda label=label, name=name: settings_page(label, name))
    section("backup", backup)
    tab("Settings")
    tap_scroll("Manage Storage")
    find("Back", timeout=5)
    shot("29-manage-storage")
    tap_scroll("Download storage limit")
    shot("30-storage-limit-picker")
    dismiss_overlay()
    tap_scroll("Remove downloaded puzzles")
    shot("31-remove-downloads")
    back()
    tap_scroll("Clear completed artwork")
    shot("31a-clear-completed-dialog")
    try:
        tap("Cancel", timeout=3)
    except RuntimeError:
        tap("OK")
    back()
    tap_scroll("About Good Pixel")
    find("Back", timeout=5)
    shot("32-about")
    tap_scroll("Open Puzzle Format")
    shot("33-open-puzzle-format")
    back()
    tap_scroll("Open-Source Licenses")
    shot("34-open-source-licenses")
    back()
    tap_scroll("Privacy")
    shot("35-about-privacy")
    back()
    back()


def setup():
    global SESSION, UDID, SERVER
    runtimes = [r for r in json.loads(sim("list", "runtimes", "-j"))["runtimes"]
                if r.get("isAvailable") and ".iOS-" in r["identifier"]]
    # Runner images can include available runtimes which reject every iPad
    # device type. Prefer the runtime verified on capture run 4, then attempt
    # the other installed iOS runtimes rather than assuming latest works.
    runtimes.sort(key=lambda r: (r["version"] == "27.2",
                                 tuple(map(int, r["version"].split(".")))), reverse=True)
    print("Available iOS runtimes:", [r["version"] for r in runtimes], flush=True)
    types = json.loads(sim("list", "devicetypes", "-j"))["devicetypes"]
    if DEVICE == "iphone-duo":
        # Only the genuine Duo simulator is acceptable; its specialized
        # runtime advertises the matching CoreSimulator device identifier.
        candidates = [d for d in types
                      if d["identifier"] == "com.apple.CoreSimulator.SimDeviceType.iPhone-Duo"]
        runtimes.sort(key=lambda r: any(d.get("identifier") ==
                      "com.apple.CoreSimulator.SimDeviceType.iPhone-Duo"
                      for d in r.get("supportedDeviceTypes", [])), reverse=True)
    else:
        candidates = [d for d in types if "iPad" in d["name"] and "13-inch" in d["name"]]
        candidates.sort(key=lambda d: ("iPad Air 13-inch (M4)" not in d["name"], "iPad Air" not in d["name"]))
    (OUT / "simulator-inventory.json").write_text(json.dumps({
        "runtimes": runtimes, "device_types": candidates}, indent=2))
    for runtime in runtimes:
        for device in candidates:
            print("Trying simulator:", device["name"], runtime["version"], flush=True)
            try:
                UDID = sim("create", "Good Pixel Capture", device["identifier"], runtime["identifier"])
                break
            except subprocess.CalledProcessError:
                continue
        if UDID:
            break
    if not UDID:
        raise RuntimeError(f"No compatible simulator type/runtime for {DEVICE}; no device substitution")
    print("Simulator:", device["name"], runtime["version"], UDID, flush=True)
    sim("boot", UDID)
    sim("bootstatus", UDID, "-b")
    try:
        sim("status_bar", UDID, "override", "--time", "9:41", "--dataNetwork", "wifi",
            "--wifiMode", "active", "--wifiBars", "3", "--batteryState", "discharging", "--batteryLevel", "100")
        sim("ui", UDID, "appearance", "light")
    except subprocess.CalledProcessError as exc:
        print(f"::warning::Optional simulator appearance override failed: {exc}", flush=True)
    meta, art = pick_package()
    seed = OUT.parent / "capture-seed.png"
    art.resize((512, 512), Image.Resampling.NEAREST).save(seed)
    sim("addmedia", UDID, str(seed))
    app = Path("src/GoodPixel.App/bin/Debug/net11.0-ios/iossimulator-arm64/GoodPixel.App.app").resolve()
    if not app.is_dir():
        raise RuntimeError(f"Simulator build not found: {app}")
    sim("install", UDID, str(app))
    SERVER = subprocess.Popen([os.environ["APPIUM_BIN"], "--address", "127.0.0.1", "--port", "4723"],
                              stdout=(OUT / "appium.log").open("w"), stderr=subprocess.STDOUT)
    for _ in range(60):
        try:
            request("GET", "/status")
            break
        except (OSError, urllib.error.URLError):
            time.sleep(1)
    else:
        raise RuntimeError("Appium did not start")
    # The CI simulator is already booted without a window. Do not let Appium
    # restart it to bring up DeviceHub or restart system services for localization.
    # The new simulator has the runner's default English locale.
    # The initial request must also allow time for the cold WebDriverAgent build.
    caps = {"platformName": "iOS", "appium:automationName": "XCUITest",
            "appium:udid": UDID, "appium:bundleId": BUNDLE, "appium:noReset": True,
            "appium:platformVersion": runtime["version"], "appium:deviceName": device["name"],
            "appium:isHeadless": True, "appium:orientation": "PORTRAIT",
            "appium:skipSyncUiDialogTranslation": True, "appium:newCommandTimeout": 180,
            "appium:wdaLaunchTimeout": 300000, "appium:wdaConnectionTimeout": 180000,
            "appium:showXcodeLog": True, "appium:waitForIdleTimeout": 1}
    print("Starting headless Appium session (including cold WDA build)", flush=True)
    SESSION = None
    for attempt in range(3):
        try:
            SESSION = request("POST", "/session",
                              {"capabilities": {"alwaysMatch": caps, "firstMatch": [{}]}},
                              timeout=900)["sessionId"]
            break
        except (OSError, urllib.error.URLError, http.client.HTTPException, RuntimeError) as exc:
            print(f"::warning::Appium session attempt {attempt + 1} failed: {exc}", flush=True)
            if attempt == 2:
                raise
            time.sleep(10)
    print("Appium session established", flush=True)
    find("Discover tab", timeout=60)
    if DEVICE == "iphone-duo":
        # Confirm that WDA is interacting with the primary folded display
        # rather than painting on one screen while recording the other.
        import xml.etree.ElementTree as ET
        app_root = ET.fromstring(wd("GET", "/source")).find("XCUIElementTypeApplication")
        if app_root is None or (app_root.get("width"), app_root.get("height")) != ("466", "678"):
            raise RuntimeError("iPhone Duo app window is not on the expected 466x678 primary display")
        print("iPhone Duo: capturing primary LCD 1 (1398x2034), app window 466x678 points", flush=True)
    return meta, art


def main():
    try:
        meta, art = setup()
        section("discover", discover)
        section("gameplay", lambda: gameplay(meta, art))
        section("artwork", artwork)
        section("create", create)
        section("settings", settings)
    except Exception as exc:
        errors.append(str(exc))
        if UDID:
            try:
                sim("io", UDID, "screenshot", *DISPLAY_ARGS, str(OUT / "setup-or-capture-failure.png"))
            except Exception:
                pass
        raise
    finally:
        try:
            stop_recording()
            if SESSION:
                request("DELETE", "/session/" + SESSION, timeout=20)
        finally:
            if SERVER:
                SERVER.terminate()
            if UDID:
                subprocess.run(["xcrun", "simctl", "shutdown", UDID], check=False)
                subprocess.run(["xcrun", "simctl", "delete", UDID], check=False)
            report = {"screenshots": captured, "video": (OUT / "gameplay.mov").is_file(),
                      "errors": errors, "device": DEVICE, "display_args": DISPLAY_ARGS}
            (OUT / "capture-report.json").write_text(json.dumps(report, indent=2))
    if errors:
        raise SystemExit("Incomplete capture; inspect report and failure screenshots")


if __name__ == "__main__":
    main()
