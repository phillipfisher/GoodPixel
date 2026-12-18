"""Read the marketing version from the app project and derive unique Apple build numbers."""
import os
from pathlib import Path
import re
import xml.etree.ElementTree as ET

project = ET.parse("src/GoodPixel.App/GoodPixel.App.csproj").getroot()
version = project.findtext("./PropertyGroup/ApplicationDisplayVersion")
bundle = project.findtext("./PropertyGroup/ApplicationId")
if bundle != os.environ["APP_BUNDLE_ID"]:
    raise SystemExit("The app project bundle ID does not match the registered App Store ID.")
if not version or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
    raise SystemExit("ApplicationDisplayVersion must be three numeric components.")
ref = os.environ["GITHUB_REF"]
if ref.startswith("refs/tags/") and ref != f"refs/tags/v{version}":
    raise SystemExit(f"Release tag must equal v{version}.")
run = int(os.environ["GITHUB_RUN_NUMBER"])
attempt = int(os.environ["GITHUB_RUN_ATTEMPT"])
if not (1 <= run <= 9999 and 1 <= attempt <= 99):
    raise SystemExit("Build-number range exhausted; update versioning deliberately.")
build = f"{run}.{attempt}"
with Path(os.environ["GITHUB_ENV"]).open("a", encoding="utf-8") as env:
    env.write(f"APP_VERSION={version}\nAPP_BUILD_NUMBER={build}\n")
print(f"Good Pixel {version} ({build})")
