#!/usr/bin/env python3
"""Synthetic-only tests for Step 33.17 capture audit (Python 3.9+)."""
import importlib.util
import io
import json
import struct
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools" / "PhotoMatchBenchmark"))
import prepare_dataset
import audit_conditions

SPEC = importlib.util.spec_from_file_location(
    "prepare_tests", ROOT / "tests/e2e/Run-PhotoDatasetPrepareTests.py")
PREP_TESTS = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PREP_TESTS)


class CaptureAuditTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="kayip-quality-")
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        for split in ("development", "holdout"):
            (self.root / split / "headphones").mkdir(parents=True)
        self.index = 1

    def make(self, count=2):
        annotations, groups = [], []
        for split in ("development", "holdout"):
            for i in range(count):
                name = f"{split[:3]}-item-{i:02d}"
                folder = self.root / split / "headphones" / name
                folder.mkdir()
                groups.append({"objectId": name, "appearanceGroup": "black-overear"})
                for j, (angle, light, back) in enumerate([
                    ("front", "daylight", "plain"),
                    ("side", "indoor", "outdoor"),
                    ("top", "dim", "cluttered")]):
                    f = folder / f"view-{j:02d}.png"
                    PREP_TESTS.write_png(f, self.index)
                    self.index += 1
                    annotations.append({
                        "image": f.relative_to(self.root).as_posix(),
                        "session": f"{split[:3]}-session-{j:02d}",
                        "angle": angle, "lighting": light, "background": back
                    })
        with redirect_stdout(io.StringIO()):
            prepare_dataset.main([
                "--root", str(self.root), "--confirm-permissions"
            ])
        self.save(annotations, groups)

    def save(self, annotations, groups):
        (self.root / "capture-conditions.json").write_text(json.dumps({
            "photos": annotations, "objects": groups
        }), encoding="utf-8")

    def metadata(self):
        return json.loads((self.root / "capture-conditions.json").read_text())

    def run_audit(self, *extra):
        with redirect_stdout(io.StringIO()) as f:
            audit_conditions.main([
                "--root", str(self.root), "--confirm-permissions", *extra
            ])
            return json.loads(f.getvalue())

    def test_positive_and_hard_negative_coverage_without_identifying_photos(self):
        self.make()
        result = self.run_audit("--dry-run")
        self.assertEqual("photo-capture-audit-v1", result["protocol"])
        self.assertEqual(0, result["crossSplitCaptureSessions"])
        self.assertEqual(2, result["splits"]["development"]["objects"])
        self.assertEqual(6, result["splits"]["development"]["photos"])
        self.assertEqual(4, result["splits"]["development"]["positivePairs"])
        self.assertEqual(1, result["splits"]["development"]["hardNegativePairs"])
        self.assertEqual(4, result["splits"]["development"]["differentAnglePositivePairs"])
        self.assertEqual(4, result["splits"]["development"]["differentLightingPositivePairs"])
        self.assertEqual(0, result["splits"]["development"]["sameSessionPositivePairs"])
        self.assertEqual(6, result["splits"]["development"]["undersizedHeaderPhotos"])
        self.assertIn("development_small_image_headers", result["flags"])
        self.assertNotIn("dev-item", json.dumps(result))
        self.assertNotIn(str(self.root), json.dumps(result))
        self.assertFalse((self.root / "quality-audit.json").exists())

    def test_report_is_exclusive_and_contains_only_aggregate_counts(self):
        self.make()
        result = self.run_audit()
        path = self.root / "quality-audit.json"
        self.assertTrue(path.is_file())
        self.assertEqual(json.loads(path.read_text()), result)
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit()
        self.assertEqual(json.loads(path.read_text()), result)

    def test_explicit_permission_required(self):
        self.make()
        with self.assertRaises(audit_conditions.DatasetError):
            with redirect_stdout(io.StringIO()):
                audit_conditions.main(["--root", str(self.root), "--dry-run"])

    def test_missing_image_annotations_are_rejected(self):
        self.make()
        x = self.metadata()
        x["photos"].pop()
        self.save(x["photos"], x["objects"])
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_invalid_condition_and_raw_personal_name_rejected(self):
        self.make()
        x = self.metadata()
        x["photos"][0]["lighting"] = "PRIVATE USER NAME"
        self.save(x["photos"], x["objects"])
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_object_appearance_labels_must_be_complete(self):
        self.make()
        x = self.metadata()
        x["objects"].pop()
        self.save(x["photos"], x["objects"])
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_manifest_cannot_claim_the_wrong_object_for_an_image(self):
        self.make()
        path = self.root / "manifest.json"
        data = json.loads(path.read_text())
        data["pairs"][0]["leftObjectId"] = "hol-item-00"
        path.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_reversed_duplicate_photo_pair_does_not_inflate_counts(self):
        self.make()
        path = self.root / "manifest.json"
        data = json.loads(path.read_text())
        repeated = dict(data["pairs"][0])
        repeated["pairId"] = "duplicate-reversed-01"
        repeated["leftImage"], repeated["rightImage"] = (
            repeated["rightImage"], repeated["leftImage"])
        data["pairs"].append(repeated)
        path.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_malformed_capture_condition_type_is_rejected(self):
        self.make()
        x = self.metadata()
        x["photos"][0]["lighting"] = ["daylight"]
        self.save(x["photos"], x["objects"])
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")

    def test_overlapping_capture_session_between_splits_is_flagged(self):
        self.make()
        data = self.metadata()
        dev_session = next(p["session"] for p in data["photos"]
                           if p["image"].startswith("development/"))
        for p in data["photos"]:
            if p["image"].startswith("holdout/"):
                p["session"] = dev_session
        self.save(data["photos"], data["objects"])
        result = self.run_audit("--dry-run")
        self.assertGreater(result["crossSplitCaptureSessions"], 0)
        self.assertIn("shared_capture_sessions_across_splits", result["flags"])

    def test_same_capture_session_can_hide_positive_pair_correlation(self):
        self.make()
        x = self.metadata()
        for p in x["photos"]:
            if p["image"].startswith("development/"):
                p["session"] = "dev-same-session"
        self.save(x["photos"], x["objects"])
        result = self.run_audit("--dry-run")
        self.assertEqual(4,
            result["splits"]["development"]["sameSessionPositivePairs"])
        self.assertIn("development_same_session_positive_pairs", result["flags"])

    def test_hard_negatives_need_shared_appearance_groups(self):
        self.make()
        x = self.metadata()
        for i, obj in enumerate(x["objects"]):
            obj["appearanceGroup"] = f"unique-style-{i:02d}"
        self.save(x["photos"], x["objects"])
        result = self.run_audit("--dry-run")
        self.assertEqual(0, result["splits"]["development"]["hardNegativePairs"])
        self.assertIn("development_no_annotated_hard_negatives", result["flags"])

    def test_larger_dataset_meets_only_count_gate_not_quality_certification(self):
        self.make(count=10)
        result = self.run_audit("--dry-run")
        self.assertTrue(result["splits"]["development"]["minimumPairCountMet"])
        self.assertTrue(result["splits"]["holdout"]["minimumPairCountMet"])
        self.assertEqual("review_needed", result["status"])
        self.assertIn("dimensions are read from file headers only",
                      result["note"].lower())

    def test_jpeg_header_dimensions_are_detected_without_image_decoder(self):
        path = self.root / "fake.jpg"
        # Minimal JPEG SOI, APP0 block, and SOF0 header; no pixel decode claim.
        payload = (b"\xff\xd8" + b"\xff\xe0" + b"\x00\x04" + b"\x00\x00" +
                   b"\xff\xc0" + b"\x00\x08" + b"\x08" +
                   struct.pack(">HH", 480, 640) + b"\x03")
        path.write_bytes(payload)
        self.assertEqual((640, 480), audit_conditions.photo_dimensions(path))

    def test_symlinked_capture_metadata_rejected_when_supported(self):
        self.make()
        src = self.root / "capture-conditions.json"
        data = self.root / "copied.json"
        data.write_bytes(src.read_bytes())
        src.unlink()
        try:
            src.symlink_to(data)
        except OSError:
            self.skipTest("Symlinks unavailable on this OS")
        with self.assertRaises(audit_conditions.DatasetError):
            self.run_audit("--dry-run")


if __name__ == "__main__":
    unittest.main(verbosity=2)
