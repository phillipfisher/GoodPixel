#!/usr/bin/env python3
"""Upload approved images and place on the editable Good Pixel version; never delete library assets or submit."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import struct
import tempfile
import time
from urllib.parse import urlsplit
from urllib.request import Request, build_opener

spec = importlib.util.spec_from_file_location("listing", Path(__file__).with_name("app-store-listing.py"))
listing = importlib.util.module_from_spec(spec)
spec.loader.exec_module(listing)
ROOT = Path(__file__).resolve().parents[2] / "appstore"
SCREEN = "APP_SCREENSHOT"
HEADER = "PRODUCT_PAGE_HEADER_ASSET"
SEARCH_RESULTS = "APP_STORE_SEARCH_RESULTS_ASSET"
SCREEN_CAT = "APP_SCREENSHOTS_AND_PREVIEWS"
CREATIVE_CAT = "CREATIVE_ASSETS"
READY = {"PREPARE_FOR_SUBMISSION", "READY_FOR_REVIEW", "WAITING_FOR_REVIEW", "IN_REVIEW", "ACCEPTED", "APPROVED"}


def load_assets():
    assets = []
    for directory, dims, category in (("iphone", (1206, 2622), SCREEN_CAT), ("ipad", (2048, 2732), SCREEN_CAT), ("promo", (5244, 2950), CREATIVE_CAT), ("search", (1920, 1280), CREATIVE_CAT)):
        for path in sorted((ROOT / "assets" / directory).glob("*.png")):
            content = path.read_bytes()
            if content[:16] != b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR" or struct.unpack(">II", content[16:24]) != dims or content[24:26] != b"\x08\x02":
                raise ValueError(f"Invalid RGB PNG or dimensions: {path.name}")
            name = "GoodPixel-" + hashlib.sha256(content).hexdigest()[:24] + "-" + path.stem[:42]
            assets.append({"path": path, "content": content, "dims": dims, "category": category, "device": directory, "name": name})
    if not 1 <= sum(a["device"] == "iphone" for a in assets) <= 10 or not 1 <= sum(a["device"] == "ipad" for a in assets) <= 10 or sum(a["device"] == "promo" for a in assets) != 1 or sum(a["device"] == "search" for a in assets) != 1:
        raise ValueError("Expected 1-10 screenshots each for iPhone and iPad, one universal header, and one dedicated search-results image")
    return assets


def relationship(kind, identifier):
    return {"data": {"type": kind, "id": identifier}}


def payload(kind, attrs, relationships=None, identifier=None):
    data = {"type": kind, "attributes": attrs}
    if relationships:
        data["relationships"] = relationships
    if identifier:
        data["id"] = identifier
    return {"data": data}


def preflight(api, config):
    root = "/v1/apps/" + listing.APP_ID
    app = api.request("GET", root)["data"]
    if app["id"] != listing.APP_ID or app["attributes"]["bundleId"] != listing.BUNDLE_ID:
        raise ValueError("Unexpected app identity")
    v = listing.exactly_one([v for v in api.list(root + "/appStoreVersions", **{"filter[platform]":"IOS","filter[versionString]":config["version"]})
                             if v["attributes"]["platform"] == "IOS" and v["attributes"]["versionString"] == config["version"]], "iOS version")
    if listing.state(v) not in listing.EDITABLE:
        raise ValueError("App version is not editable")
    loc = listing.exactly_one([x for x in api.list(listing.resource_path(v) + "/appStoreVersionLocalizations")
                               if x["attributes"]["locale"] == config["locale"]], "version localization")
    library = api.request("GET", root + "/assetLibrary")["data"]
    ref = api.request("GET", "/v1/appAssetLibraryRefData?filter%5Bfeatures%5D=APP_STORE_VERSIONS")["data"]
    attrs = listing.exactly_one(ref, "asset reference catalog")["attributes"]
    return loc, library, attrs


def targets(ref, asset):
    dims = asset["dims"]
    placement_type = SCREEN if asset["category"] == SCREEN_CAT else SEARCH_RESULTS if asset["device"] == "search" else HEADER
    specs = {s["specId"] for s in ref["imageSpecs"]
             if s["dimensions"]["minWidth"] <= dims[0] <= s["dimensions"]["maxWidth"]
             and s["dimensions"]["minHeight"] <= dims[1] <= s["dimensions"]["maxHeight"]
             and any(x.lower().lstrip(".") == "png" for x in s["fileExtensions"]) and len(asset["content"]) <= s["maxFileSize"]}
    if not specs:
        raise ValueError(f"No Apple specification for {dims}")
    feature = listing.exactly_one([f for f in ref["features"] if f["featureId"] == "APP_STORE_VERSIONS"], "store version feature")
    policies = {p["placementType"]: {g: l["maxCount"] for l in p["groupLimits"] for g in l["groupIds"]} for p in feature["placementPolicies"]}
    profiles = {p["placementProfileGroupId"]: p for p in ref["placementProfileGroups"]}
    result = []
    for typ in ref["placementTypes"]:
        tid = typ["placementTypeId"]
        if tid != placement_type: continue
        if asset["category"] not in typ["acceptsAssetCategories"]: continue
        candidates = []
        for mapping in typ["specMappings"]:
            group = mapping["placementGroupId"]
            compatible = specs.intersection(mapping["specs"])
            if not compatible or group not in policies.get(tid, {}): continue
            if asset["category"] == SCREEN_CAT and asset["device"].upper() not in group: continue
            if asset["category"] == CREATIVE_CAT:
                platform = profiles.get(group, {}).get("platform", "")
                if any(x in platform for x in ("MAC","TV","VISION","WATCH")): continue
            candidates.append((tid, group, compatible, policies[tid][group]))
        if asset["category"] == SCREEN_CAT and len(candidates) > 1:
            preferred = [c for c in candidates if ("IPHONE_DYNAMIC_ISLAND_MEDIUM" in c[1] if asset["device"] == "iphone" else ("IPAD" in c[1] and ("LARGE" in c[1] or "13" in c[1])))]
            if len(preferred) == 1: candidates = preferred
            else: raise ValueError(f"Ambiguous {asset['device']} placement: {[c[1] for c in candidates]}")
        result.extend(candidates)
    if not result:
        raise ValueError(f"No compatible Apple placement for {asset['path'].name}; specs={sorted(specs)}; available placement types={[(t['placementTypeId'], t['acceptsAssetCategories'], t['specMappings']) for t in ref['placementTypes'] if t['placementTypeId'] == placement_type]}; policy groups={policies.get(placement_type)}")
    return result


def upload_parts(content, operations):
    if not operations: raise ValueError("Missing upload operations")
    ranges = sorted((o["offset"], o["length"]) for o in operations)
    end = 0
    for offset, length in ranges:
        if offset != end or length <= 0: raise ValueError("Invalid upload ranges")
        end += length
    if end != len(content): raise ValueError("Upload ranges do not cover exact bytes")
    opener = build_opener(listing.NoRedirect())
    for op in operations:
        u = urlsplit(op["url"])
        if u.scheme != "https" or not u.hostname or not u.hostname.endswith(".apple.com") or u.username or u.password or op["method"] != "PUT":
            raise ValueError("Unexpected Apple upload endpoint")
        headers = {h["name"]: h["value"] for h in op["requestHeaders"]}
        if any(k.lower() in ("authorization","cookie") for k in headers): raise ValueError("Unexpected upload auth header")
        try:
            with opener.open(Request(op["url"], data=content[op["offset"]:op["offset"]+op["length"]], headers=headers, method="PUT"),timeout=60) as resp:
                if not 200 <= resp.status < 300: raise RuntimeError("Upload did not succeed")
        except Exception:
            raise RuntimeError("Apple asset byte upload failed; retry after inspecting reservation") from None


def get_image(api, library, asset, existing):
    matches = [x for x in existing if x["attributes"].get("referenceName") == asset["name"]]
    if len(matches) > 1: raise ValueError("Duplicate matching Apple assets")
    if matches:
        image = api.request("GET", listing.resource_path(matches[0]))["data"]
        a = image["attributes"]
        if a["fileSize"] != len(asset["content"]) or a["category"] != asset["category"]: raise ValueError("Existing asset differs")
    else:
        image = api.request("POST","/v1/appAssetLibraryImages",payload("appAssetLibraryImages",
                    {"fileName":asset["path"].name,"fileSize":len(asset["content"]),"category":asset["category"],"referenceName":asset["name"]},
                    {"assetLibrary":relationship("appAssetLibraries",library["id"])}))["data"]
    if image["attributes"]["state"] == "AWAITING_UPLOAD":
        upload_parts(asset["content"], image["attributes"]["uploadOperations"])
        api.request("PATCH",listing.resource_path(image),payload("appAssetLibraryImages",{"uploaded":True},identifier=image["id"]))
    return image


def wait_ready(api, image, asset, allowed):
    until = time.monotonic() + 240
    while time.monotonic() < until:
        image = api.request("GET",listing.resource_path(image))["data"]
        a = image["attributes"]
        if a["state"] in READY:
            if a.get("specId") not in allowed: raise ValueError("Apple processed image into an unexpected specification")
            print("Processed:", asset["path"].name, flush=True)
            return image
        if a["state"] not in {"UPLOAD_COMPLETE","AWAITING_UPLOAD"}: raise ValueError(f"Asset processing state {a['state']}: {asset['path'].name}")
        time.sleep(5)
    raise RuntimeError("Apple processing pending; rerun to resume without duplicating")


def placements(api, loc, typ, group):
    return api.list(listing.resource_path(loc)+"/placements", **{"filter[placementType]":typ,"filter[placementGroup]":group,"sort":"placementGroupPosition","include":"image"})


def image_id(p):
    return p.get("relationships",{}).get("image",{}).get("data",{}).get("id")


def create_placement(api, loc, typ, group, identifier):
    return api.request("POST","/v1/appAssetLibraryPlacements",payload("appAssetLibraryPlacements",
        {"placementType":typ,"placementGroup":group},{"image":relationship("appAssetLibraryImages",identifier),"appStoreVersionLocalization":relationship("appStoreVersionLocalizations",loc["id"])}))["data"]


def search_replacement(current, desired_names, by_id, header_ids, typ, limit):
    unknown = [p for p in current if by_id.get(image_id(p)) not in desired_names]
    if not unknown:
        return None
    # Only the approved transition from the existing managed universal header
    # to a dedicated search image is authorized. Never touch a header placement.
    if typ == SEARCH_RESULTS and limit == 1 and len(current) == 1 and image_id(current[0]) in header_ids:
        return current[0]
    raise ValueError(f"Unmanaged media in {typ}; will not overwrite")


def replace_search_placement(api, loc, group, previous, new_image):
    old_image = image_id(previous)
    # Re-read immediately before the only destructive step; the old library
    # image and its product-page-header placement are not deleted.
    current = placements(api,loc,SEARCH_RESULTS,group)
    if len(current) != 1 or current[0]["id"] != previous["id"] or image_id(current[0]) != old_image:
        raise ValueError("Search-result placement changed unexpectedly")
    try:
        api.request("DELETE","/v1/appAssetLibraryPlacements/"+listing.quote(previous["id"],safe=""))
        create_placement(api,loc,SEARCH_RESULTS,group,new_image)
    except (ValueError, RuntimeError, OSError, KeyError):
        actual = placements(api,loc,SEARCH_RESULTS,group)
        if len(actual) == 1 and image_id(actual[0]) == new_image:
            return actual
        if not actual:
            create_placement(api,loc,SEARCH_RESULTS,group,old_image)
            restored = placements(api,loc,SEARCH_RESULTS,group)
            if len(restored) != 1 or image_id(restored[0]) != old_image:
                raise RuntimeError("Search replacement failed and restoration could not be verified") from None
            raise RuntimeError("Search replacement failed; prior search placement restored") from None
        raise
    actual = placements(api,loc,SEARCH_RESULTS,group)
    if len(actual) != 1 or image_id(actual[0]) != new_image:
        raise RuntimeError("Search replacement verification failed")
    return actual


def sync(api, config, assets, apply):
    loc, library, ref = preflight(api,config)
    groups = {}
    by_asset = {}
    for asset in assets:
        ts = targets(ref,asset)
        by_asset[asset["name"]] = ts
        for typ,group,_,limit in ts:
            g=groups.setdefault((typ,group),{"limit":limit,"assets":[]})
            g["assets"].append(asset)
            if len(g["assets"]) > limit: raise ValueError("Apple placement limit exceeded")
    existing = api.list(listing.resource_path(library)+"/images")
    by_id = {x["id"]:x["attributes"].get("referenceName") for x in existing}
    # All target slots checked before mutation. Only a recognized header reused
    # as the search result may be replaced; all unrelated placements are kept.
    for (typ,group),g in groups.items():
        g["current"]=placements(api,loc,typ,group)
    header_names={a["name"] for a in assets if a["device"]=="promo"}
    header_ids={image_id(p) for (typ,_),g in groups.items() if typ==HEADER for p in g["current"] if by_id.get(image_id(p)) in header_names}
    for (typ,group),g in groups.items():
        desired={a["name"] for a in g["assets"]}
        if len(g["current"]) > g["limit"]: raise ValueError("Unexpected existing placement count")
        g["replace"]=search_replacement(g["current"],desired,by_id,header_ids,typ,g["limit"])
        print(f"{typ}/{group}: {len(g['assets'])} desired, {len(g['current'])} existing",flush=True)
        if g["replace"]:
            print("Will replace the reused header in search results only; keeping both library image and header placement.",flush=True)
    if not apply:
        print("Read-only asset preview; no upload or placement")
        return
    images = {a["name"]:get_image(api,library,a,existing) for a in assets}
    for a in assets:
        allowed = set.intersection(*(set(t[2]) for t in by_asset[a["name"]]))
        images[a["name"]] = wait_ready(api,images[a["name"]],a,allowed)
    for (typ,group),g in groups.items():
        if g["replace"]:
            current=replace_search_placement(api,loc,group,g["replace"],images[g["assets"][0]["name"]]["id"])
        else:
            current = placements(api,loc,typ,group)
        p_by_img = {image_id(p):p["id"] for p in current}
        if len(p_by_img)!=len(current) or set(p_by_img)-{images[a["name"]]["id"] for a in g["assets"]}: raise ValueError("Placement state changed unexpectedly")
        order = []
        for a in g["assets"]:
            image=images[a["name"]]
            if image["id"] not in p_by_img:
                p=create_placement(api,loc,typ,group,image["id"])
                p_by_img[image["id"]]=p["id"]
            order.append(p_by_img[image["id"]])
        if len(order)>1 and [p["id"] for p in placements(api,loc,typ,group)] != order:
            api.request("POST","/v1/appAssetLibraryPlacementOrderingRequests",payload("appAssetLibraryPlacementOrderingRequests",
                {"placementGroup":group},{"orderedPlacements":{"data":[{"type":"appAssetLibraryPlacements","id":p} for p in order]},"appStoreVersionLocalization":relationship("appStoreVersionLocalizations",loc["id"])}))
        actual=placements(api,loc,typ,group)
        if [p["id"] for p in actual]!=order: raise RuntimeError("Placement verification failed")
        print(f"Verified {len(actual)} placements: {typ}/{group}",flush=True)
    print("All requested media placements verified. No review or release submitted.")


def main():
    p=argparse.ArgumentParser();p.add_argument("mode",choices=["validate","preview","apply"]);args=p.parse_args()
    assets=load_assets()
    config=listing.validate(json.loads((ROOT/"listing.json").read_text()))
    if args.mode=="validate":
        print(f"Validated {len(assets)} RGB PNG assets.");return
    with tempfile.TemporaryDirectory() as d:
        k=Path(d)/"AuthKey.p8";k.write_text(os.environ["APP_STORE_CONNECT_PRIVATE_KEY"].replace("\r","").strip()+"\n");k.chmod(0o600)
        sync(listing.Apple(os.environ["APP_STORE_CONNECT_ISSUER_ID"],os.environ["APP_STORE_CONNECT_KEY_ID"],k),config,assets,args.mode=="apply")


if __name__=="__main__":
    try: main()
    except (ValueError,RuntimeError,OSError,KeyError) as e: raise SystemExit(f"Asset sync failed: {e}") from None

