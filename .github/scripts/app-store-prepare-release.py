#!/usr/bin/env python3
"""Prepare an exact signed TestFlight delivery without submitting or replacing existing media."""
import argparse, importlib.util, json, os, tempfile
from pathlib import Path
from urllib.request import urlopen

def load(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod

listing = load("listing", "app-store-listing.py")
assets = load("assets", "app-store-assets.py")
ROOT = listing.META_PATH.parent
CONFIG = listing.validate(json.loads(listing.META_PATH.read_text()))
RELEASE = json.loads((ROOT / "release-selection.json").read_text())
ROOT_API = "/v1/apps/" + listing.APP_ID

def eligibility(b):
    a = b["attributes"]
    return a.get("processingState") == "VALID" and a.get("expired") is False and a.get("buildAudienceType") != "INTERNAL_ONLY"

def candidate(api):
    app = api.request("GET", ROOT_API)["data"]
    if app["id"] != listing.APP_ID or app["attributes"]["bundleId"] != listing.BUNDLE_ID:
        raise ValueError("App identity mismatch")
    versions = api.list(ROOT_API + "/appStoreVersions", **{"filter[platform]":"IOS"})
    print("iOS listing versions:", [(v["attributes"]["versionString"],listing.state(v)) for v in versions], flush=True)
    p = listing.exactly_one([p for p in api.list("/v1/preReleaseVersions", **{"filter[app]":listing.APP_ID,"filter[platform]":"IOS","filter[version]":CONFIG["version"]}) if p["attributes"]["version"]==CONFIG["version"] and p["attributes"]["platform"]=="IOS"], "exact prerelease")
    builds = api.list("/v1/builds", **{"filter[app]":listing.APP_ID,"filter[preReleaseVersion]":p["id"],"sort":"-uploadedDate"})
    for b in builds:
        a=b["attributes"]
        print("TestFlight:", a.get("version"), a.get("processingState"), "expired", a.get("expired"), "audience", a.get("buildAudienceType"), flush=True)
    target=listing.exactly_one([b for b in builds if b["attributes"]["version"]==RELEASE["build"]],"signed build")
    latest=next((b for b in builds if b["attributes"].get("expired") is not True and b["attributes"].get("buildAudienceType")!="INTERNAL_ONLY" and b["attributes"].get("processingState") not in ("FAILED","INVALID")),None)
    if not eligibility(target) or not latest or latest["id"]!=target["id"]:
        raise ValueError("Expected build is not the latest eligible candidate; no automatic substitution")
    print("Confirmed latest eligible TestFlight:", CONFIG["version"], RELEASE["build"], flush=True)
    return target,versions

def review(api, version, versions):
    path=listing.resource_path(version)+"/appStoreReviewDetail"
    try: detail=api.request("GET",path).get("data")
    except RuntimeError as e:
        if "HTTP 404" not in str(e): raise
        detail=None
    attrs={"notes": (ROOT/"review-notes.md").read_text().strip(), "demoAccountRequired":False}
    contact=("contactFirstName","contactLastName","contactPhone","contactEmail")
    current=detail["attributes"] if detail else {}
    missing=[k for k in contact if not current.get(k)]
    if missing:
        for old in versions:
            if old["id"]==version["id"]: continue
            try: existing=api.request("GET",listing.resource_path(old)+"/appStoreReviewDetail").get("data")
            except RuntimeError: continue
            if existing and all(existing["attributes"].get(k) for k in contact):
                attrs.update({k:existing["attributes"][k] for k in missing});break
    if detail:
        changes={k:v for k,v in attrs.items() if current.get(k)!=v}
        if changes: api.request("PATCH",listing.resource_path(detail),{"data":{"type":"appStoreReviewDetails","id":detail["id"],"attributes":changes}})
    else:
        api.request("POST","/v1/appStoreReviewDetails",{"data":{"type":"appStoreReviewDetails","attributes":attrs,"relationships":{"appStoreVersion":{"data":{"type":"appStoreVersions","id":version["id"]}}}}})
    actual=api.request("GET",path)["data"]["attributes"]
    if any(actual.get(k)!=v for k,v in attrs.items()): raise RuntimeError("Review detail mismatch")
    print("Verified review notes; existing review contact complete:",all(actual.get(k) for k in contact),flush=True)

def media(api, apply, upload):
    loc, library, ref = assets.preflight(api, CONFIG)
    groups={}
    for a in assets.load_assets():
        for typ,group,allowed,limit in assets.targets(ref,a):
            groups.setdefault((typ,group),[]).append((a,allowed))
    old=api.list(listing.resource_path(library)+"/images")
    for (typ,group),wanted in groups.items():
        current=assets.placements(api,loc,typ,group)
        print(f"Existing {typ}/{group}: {len(current)} placement(s)",flush=True)
        if current:
            # Preserve all previously placed media, including order.
            print("Retaining existing placements.",flush=True)
            continue
        if not (apply and upload):
            print("Empty placement group; existing approved art can be reused by explicit upload.",flush=True)
            continue
        # Only fill an empty placement group with the prior approved artwork.
        for a,allowed in wanted:
            image=assets.wait_ready(api,assets.get_image(api,library,a,old),a,allowed)
            assets.create_placement(api,loc,typ,group,image["id"])
        actual=assets.placements(api,loc,typ,group)
        if len(actual)!=len(wanted): raise RuntimeError("Media count verification failed")
        print("Verified reused existing approved artwork:",typ,group,len(actual),flush=True)

def main():
    p=argparse.ArgumentParser()
    p.add_argument("mode",choices=["validate","preview","apply"])
    p.add_argument("--reuse-existing-assets",action="store_true")
    args=p.parse_args()
    if CONFIG["version"]!=RELEASE["version"]: raise ValueError("Release version mismatch")
    if args.mode=="validate":
        print("Validated version metadata and exact build selection.");return
    with tempfile.TemporaryDirectory() as d:
        key=Path(d)/"AuthKey.p8";key.write_text(os.environ["APP_STORE_CONNECT_PRIVATE_KEY"].replace("\r","").strip()+"\n");key.chmod(0o600)
        api=listing.Apple(os.environ["APP_STORE_CONNECT_ISSUER_ID"],os.environ["APP_STORE_CONNECT_KEY_ID"],key)
        target,versions=candidate(api)
        for url in (CONFIG["versionMetadata"]["supportUrl"],CONFIG["versionMetadata"]["marketingUrl"],CONFIG["appMetadata"]["privacyPolicyUrl"]):
            with urlopen(url,timeout=20) as response:
                if response.status!=200: raise RuntimeError("Website URL not ready")
                print("Verified website URL:",url,flush=True)
        if args.mode=="preview":
            listing.sync(api,CONFIG,False)
            return
        listing.sync(api,CONFIG,True)
        version=listing.exactly_one([v for v in api.list(ROOT_API+"/appStoreVersions",**{"filter[platform]":"IOS","filter[versionString]":CONFIG["version"]}) if v["attributes"]["versionString"]==CONFIG["version"]],"editable version")
        if listing.state(version) not in listing.EDITABLE: raise ValueError("Version not editable")
        path=listing.resource_path(version)
        if version["attributes"].get("releaseType")!="MANUAL":
            api.request("PATCH",path,{"data":{"type":"appStoreVersions","id":version["id"],"attributes":{"releaseType":"MANUAL"}}})
        if api.request("GET",path)["data"]["attributes"]["releaseType"]!="MANUAL": raise RuntimeError("Manual release verification failed")
        print("Verified manual release.",flush=True)
        target,_=candidate(api)
        rel=path+"/relationships/build"
        prior=api.request("GET",rel).get("data")
        if (prior or {}).get("id")!=target["id"]:
            if api.request("GET",rel).get("data")!=prior: raise RuntimeError("Selection changed unexpectedly")
            api.request("PATCH",rel,{"data":{"type":"builds","id":target["id"]}})
        if (api.request("GET",rel).get("data") or {}).get("id")!=target["id"]: raise RuntimeError("Build readback mismatch")
        print("Verified selected App Store build:",CONFIG["version"],RELEASE["build"],flush=True)
        review(api,version,versions)
        media(api,True,args.reuse_existing_assets)
        if listing.plan(api,CONFIG): raise RuntimeError("Metadata readback mismatch")
        print("Verified listing; no review submission or public release performed.",flush=True)

if __name__=="__main__":
    try: main()
    except (ValueError,RuntimeError,OSError,KeyError) as e: raise SystemExit(f"Release preparation failed: {e}") from None
