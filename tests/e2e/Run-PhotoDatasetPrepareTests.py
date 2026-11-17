#!/usr/bin/env python3
"""Offline tests for consented photo-dataset preparation (Python stdlib only)."""
import importlib.util
import io
import json
import subprocess
import struct
import tempfile
import unittest
import zlib
from contextlib import redirect_stdout
from pathlib import Path

MODULE_PATH = Path(__file__).resolve().parents[2] / "tools" / "PhotoMatchBenchmark" / "prepare_dataset.py"
SPEC = importlib.util.spec_from_file_location("prepare_dataset", MODULE_PATH)
prepare = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(prepare)


def chunk(kind, payload):
    return (struct.pack("!I", len(payload)) + kind + payload +
            struct.pack("!I", zlib.crc32(kind + payload) & 0xffffffff))


def write_png(path, seed):
    w, h = 64, 64
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            tone = ((x * (seed + 3) + y * (seed + 7)) % 190) + 20
            raw.extend((tone, 255 - tone, (tone + 31) % 256))
    path.write_bytes(
        b"\x89PNG\r\n\x1a\n" +
        chunk(b"IHDR", struct.pack("!2I5B", w, h, 8, 2, 0, 0, 0)) +
        chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(b"IEND", b""))


class PreparationTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="kayip-dataset-")
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        (self.root / "development").mkdir()
        (self.root / "holdout").mkdir()
        self.seed = 1

    def add_object(self, split, label, views=3, category="headphones"):
        folder = self.root / split / category / label
        folder.mkdir(parents=True)
        for n in range(views):
            write_png(folder / f"view-{n + 1:02d}.png", self.seed)
            self.seed += 1
        return folder

    def make_dataset(self, count=2, views=3):
        for split in ("development", "holdout"):
            for i in range(count):
                self.add_object(split, f"{split[:3]}-item-{i:02d}", views)

    def run_builder(self, *flags):
        with io.StringIO() as buffer, redirect_stdout(buffer):
            prepare.main(["--root", str(self.root), *flags])
            return json.loads(buffer.getvalue())

    def test_explicit_consent_required_even_for_dry_run(self):
        self.make_dataset()
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--dry-run")
        self.assertFalse((self.root / "manifest.json").exists())

    def test_two_views_positive_and_hard_negative_are_labelled(self):
        self.make_dataset(count=2, views=3)
        result = self.run_builder("--confirm-permissions")
        self.assertEqual(12, result["imageCount"])
        self.assertEqual("insufficient_labelled_photos", result["status"])
        self.assertFalse(result["readyForExploration"])
        pairs = json.loads((self.root / "manifest.json").read_text())["pairs"]
        self.assertEqual(len(pairs), 10)
        self.assertEqual(len({p["pairId"] for p in pairs}), len(pairs))
        for p in pairs:
            self.assertEqual(p["samePhysicalObject"],
                             p["leftObjectId"] == p["rightObjectId"])
            self.assertEqual(p["leftImage"].split("/")[0], p["split"])
            self.assertEqual(p["rightImage"].split("/")[0], p["split"])
            self.assertNotEqual(p["leftImage"], p["rightImage"])
            if not p["samePhysicalObject"]:
                self.assertEqual(p["leftImage"].split("/")[1],
                                 p["rightImage"].split("/")[1])

    def test_generated_manifest_runs_existing_offline_benchmark(self):
        self.make_dataset(count=2, views=3)
        self.run_builder("--confirm-permissions")
        repo = MODULE_PATH.parents[2]
        output = self.root / "benchmark-aggregate.json"
        result = subprocess.run([
            "dotnet", "run", "--project",
            str(repo / "tools/PhotoMatchBenchmark/PhotoMatchBenchmark.csproj"),
            "--", "--manifest", str(self.root / "manifest.json"),
            "--root", str(self.root), "--output", str(output),
        ], cwd=repo, capture_output=True, text=True, timeout=150)
        self.assertEqual(0, result.returncode, result.stderr)
        data = json.loads(output.read_text(encoding="utf-8"))
        self.assertEqual(data["scoredPairs"], 10)
        self.assertEqual(data["evaluation"]["status"],
                         "insufficient_development_data")
        self.assertNotIn("dev-item", output.read_text(encoding="utf-8"))
        self.assertNotIn(str(self.root), output.read_text(encoding="utf-8"))

    def test_dry_run_never_creates_manifest(self):
        self.make_dataset()
        result = self.run_builder("--confirm-permissions", "--dry-run")
        self.assertFalse(result["manifestCreated"])
        self.assertFalse((self.root / "manifest.json").exists())

    def test_rejects_overwriting_manifest(self):
        self.make_dataset()
        self.run_builder("--confirm-permissions")
        previous = (self.root / "manifest.json").read_bytes()
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions")
        self.assertEqual(previous, (self.root / "manifest.json").read_bytes())

    def test_rejects_duplicate_photo_bytes_even_under_new_label(self):
        self.make_dataset()
        a = self.root / "development/headphones/dev-item-00/view-01.png"
        b = self.root / "holdout/headphones/hol-item-00/view-02.png"
        b.write_bytes(a.read_bytes())
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_same_physical_id_cannot_appear_in_holdout(self):
        self.make_dataset()
        src = self.root / "holdout/headphones/hol-item-00"
        src.rename(self.root / "holdout/headphones/dev-item-00")
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_invalid_personal_identifier_label_rejected(self):
        self.make_dataset()
        src = self.root / "development/headphones/dev-item-00"
        src.rename(self.root / "development/headphones/Test User 01")
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_missing_second_photo_rejected(self):
        self.make_dataset()
        (self.root / "development/headphones/dev-item-00/view-03.png").unlink()
        (self.root / "development/headphones/dev-item-00/view-02.png").unlink()
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_symlink_rejected_if_supported(self):
        self.make_dataset()
        folder = self.root / "development/headphones/dev-item-00"
        link = folder / "view-link.png"
        try:
            link.symlink_to(folder / "view-01.png")
        except OSError:
            self.skipTest("Symlink creation unavailable")
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_exif_marker_fails_metadata_gate(self):
        self.make_dataset()
        path = self.root / "development/headphones/dev-item-00/view-01.png"
        data = path.read_bytes()
        # Insert EXIF marker into a file that otherwise has valid PNG signature.
        path.write_bytes(data + b"eXIf")
        with self.assertRaises(prepare.DatasetError):
            self.run_builder("--confirm-permissions", "--dry-run")

    def test_minimum_pair_count_gate_with_multiple_objects(self):
        self.make_dataset(count=10, views=3)
        status = self.run_builder("--confirm-permissions", "--dry-run")
        self.assertTrue(status["readyForExploration"])
        self.assertEqual(60, status["imageCount"])
        self.assertEqual(80, status["pairCount"])
        self.assertEqual(20, status["splits"]["development"]["positivePairs"])
        self.assertEqual(20, status["splits"]["holdout"]["negativePairs"])
        self.assertFalse(status["manifestCreated"])
        self.assertEqual(status["status"], "exploratory_only")


if __name__ == "__main__":
    unittest.main(verbosity=2)
