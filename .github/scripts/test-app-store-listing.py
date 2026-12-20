#!/usr/bin/env python3
import copy
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import Mock, MagicMock

spec = importlib.util.spec_from_file_location("listing", Path(__file__).with_name("app-store-listing.py"))
listing = importlib.util.module_from_spec(spec)
spec.loader.exec_module(listing)


def item(kind, id, **attrs):
    return {"type": kind, "id": id, "attributes": attrs}


class FakeApple:
    def __init__(self):
        self.app = item("apps", listing.APP_ID, bundleId=listing.BUNDLE_ID)
        self.version = item("appStoreVersions", "v", platform="IOS", versionString="1.0",
                            appVersionState="PREPARE_FOR_SUBMISSION", copyright="")
        self.loc = item("appStoreVersionLocalizations", "vl", locale="en-US", description="Old")
        self.info = item("appInfos", "i", state="PREPARE_FOR_SUBMISSION")
        self.info_loc = item("appInfoLocalizations", "il", locale="en-US", subtitle="Keep me")
        self.items = {listing.resource_path(x): x for x in
                      (self.app, self.version, self.loc, self.info, self.info_loc)}
        root = listing.resource_path(self.app)
        self.collections = {root + "/appStoreVersions": [self.version],
                            root + "/appInfos": [self.info],
                            listing.resource_path(self.version) + "/appStoreVersionLocalizations": [self.loc],
                            listing.resource_path(self.info) + "/appInfoLocalizations": [self.info_loc]}
        self.patches = []
        self.posts = []

    def list(self, path, **params):
        return self.collections[path]

    def request(self, method, path, payload=None):
        if method == "POST":
            assert path == "/v1/appStoreVersions"
            self.posts.append(payload["data"])
            self.version["attributes"].update(payload["data"]["attributes"], appVersionState="PREPARE_FOR_SUBMISSION")
            self.collections[listing.resource_path(self.app) + "/appStoreVersions"] = [self.version]
            return {"data": self.version}
        result = self.items[path]
        if method == "PATCH":
            assert payload["data"]["id"] == result["id"]
            self.patches.append(payload["data"])
            result["attributes"].update(payload["data"]["attributes"])
        else:
            assert method == "GET"
        return {"data": result}


class Tests(unittest.TestCase):
    def setUp(self):
        self.config = json.loads(listing.META_PATH.read_text())
        # These API fixtures test the current listing version, regardless of
        # a future legitimate edit to the version field.
        self.config["version"] = "1.0"
        self.config["appMetadata"].pop("subtitle", None)
        self.config["appMetadata"].pop("name", None)
        listing.validate(self.config)
        self.api = FakeApple()

    def test_limits(self):
        bad = copy.deepcopy(self.config)
        bad["versionMetadata"]["keywords"] = "a" * 101
        with self.assertRaises(ValueError):
            listing.validate(bad)

    def test_name_and_subtitle(self):
        self.config["appMetadata"].update(name="Good Pixel: Color by Number", subtitle="Ad-Free Pixel Art Coloring")
        listing.validate(self.config)
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(self.api.info_loc["attributes"]["name"], self.config["appMetadata"]["name"])
        self.assertEqual(self.api.info_loc["attributes"]["subtitle"], self.config["appMetadata"]["subtitle"])
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(len(self.api.patches), 3)
        for field in ("name", "subtitle"):
            bad = copy.deepcopy(self.config)
            bad["appMetadata"][field] = "a" * 31
            with self.assertRaises(ValueError):
                listing.validate(bad)

    def test_unknown_field_rejected(self):
        self.config["appMetadata"]["releaseType"] = "AFTER_APPROVAL"
        with self.assertRaises(ValueError):
            listing.validate(self.config)

    def test_preview_no_patch(self):
        listing.sync(self.api, self.config)
        self.assertEqual(self.api.patches, [])

    def test_apply_readback_idempotent_and_preserve_subtitle(self):
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(len(self.api.patches), 3)
        self.assertEqual(self.api.info_loc["attributes"]["subtitle"], "Keep me")
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(len(self.api.patches), 3)

    def test_missing_version_preview_and_apply(self):
        self.config["version"] = "1.0.1"
        self.api.version["attributes"]["appVersionState"] = "READY_FOR_SALE"
        listing.sync(self.api, self.config)
        self.assertFalse(self.api.posts)
        self.assertFalse(self.api.patches)
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(len(self.api.posts), 1)
        self.assertEqual(self.api.posts[0]["attributes"]["releaseType"], "MANUAL")
        listing.sync(self.api, self.config, apply=True)
        self.assertEqual(len(self.api.posts), 1)

    def test_missing_version_blocked_by_editable_version(self):
        self.config["version"] = "1.0.1"
        with self.assertRaises(ValueError):
            listing.sync(self.api, self.config, apply=True)
        self.assertFalse(self.api.posts)

    def test_wrong_bundle(self):
        self.api.app["attributes"]["bundleId"] = "wrong"
        with self.assertRaises(ValueError):
            listing.sync(self.api, self.config, apply=True)
        self.assertFalse(self.api.patches)

    def test_noneditable(self):
        self.api.version["attributes"]["appVersionState"] = "IN_REVIEW"
        with self.assertRaises(ValueError):
            listing.sync(self.api, self.config, apply=True)
        self.assertFalse(self.api.patches)

    def test_ambiguous_app_info(self):
        self.api.collections[listing.resource_path(self.api.app) + "/appInfos"].append(self.api.info)
        with self.assertRaises(ValueError):
            listing.sync(self.api, self.config, apply=True)
        self.assertFalse(self.api.patches)

    def test_missing_localization_preflight(self):
        self.api.collections[listing.resource_path(self.api.info) + "/appInfoLocalizations"] = []
        with self.assertRaises(ValueError):
            listing.sync(self.api, self.config, apply=True)
        self.assertFalse(self.api.patches)

    def test_sign_jwt(self):
        with tempfile.TemporaryDirectory() as d:
            key = Path(d) / "test.pem"
            subprocess.run(["openssl", "ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", str(key)], check=True)
            jwt = listing.Apple("test-issuer", "test-key", key).token()
            self.assertEqual(len(jwt.split(".")), 3)
            import base64
            self.assertEqual(len(base64.urlsafe_b64decode(jwt.split(".")[-1] + "==")), 64)

    def test_no_content_response(self):
        api = listing.Apple("test-issuer", "test-key", Path("unused"))
        api.token = Mock(return_value="test")
        api.opener = Mock()
        response = MagicMock()
        response.__enter__.return_value.status = 204
        api.opener.open.return_value = response
        self.assertEqual(api.request("DELETE", "/v1/appAssetLibraryPlacements/old"), {})


if __name__ == "__main__":
    unittest.main()

