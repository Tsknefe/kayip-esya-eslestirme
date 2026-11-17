#!/usr/bin/env python3
"""CI-only local smoke test for the opt-in photo benchmark.

Generates tiny synthetic PNG pairs without Pillow, network, live databases,
user photos, account data or existing demo folders.
"""
import json
import struct
import subprocess
import tempfile
import zlib
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
PROJECT = REPO / "tools" / "PhotoMatchBenchmark" / "PhotoMatchBenchmark.csproj"


def chunk(kind, data):
    return struct.pack("!I", len(data)) + kind + data + struct.pack(
        "!I", zlib.crc32(kind + data) & 0xFFFFFFFF
    )


def png(path, pattern, variation):
    width, height = 180, 160
    raw = bytearray()
    for y in range(height):
        raw.append(0)
        for x in range(width):
            if pattern == "vertical":
                tone = 235 if x // 18 % 2 else 22
            elif pattern == "horizontal":
                tone = 235 if y // 18 % 2 else 22
            elif pattern == "diagonal":
                tone = 235 if (x + y) // 20 % 2 else 22
            else:
                tone = 235 if (x - y + 400) // 20 % 2 else 22
            if variation and 20 < x < 28 and 20 < y < 28:
                tone = 128
            raw.extend([tone, tone, tone])
    path.write_bytes(
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack("!2I5B", width, height, 8, 2, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(bytes(raw)))
        + chunk(b"IEND", b"")
    )


def main():
    with tempfile.TemporaryDirectory(prefix="kayip-benchmark-") as t:
        folder = Path(t)
        names = {
            "d1a": ("vertical", False), "d1b": ("vertical", True),
            "d2a": ("horizontal", False),
            "h1a": ("diagonal", False), "h1b": ("diagonal", True),
            "h2a": ("other", False)
        }
        for name, (pattern, variation) in names.items():
            png(folder / (name + ".png"), pattern, variation)

        def pair(pid, split, left_id, right_id, left_img, right_img):
            return {
                "pairId": pid, "split": split,
                "leftObjectId": left_id, "rightObjectId": right_id,
                "samePhysicalObject": left_id == right_id,
                "leftImage": left_img + ".png",
                "rightImage": right_img + ".png"
            }

        manifest = folder / "manifest.json"
        output = folder / "aggregate.json"
        pairs = [
            pair("dev-same","development","dev-A","dev-A","d1a","d1b"),
            pair("dev-different","development","dev-A","dev-B","d1a","d2a"),
            pair("hold-same","holdout","hold-A","hold-A","h1a","h1b"),
            pair("hold-different","holdout","hold-A","hold-B","h1a","h2a")
        ]

        def run(items, target=output):
            manifest.write_text(json.dumps({"pairs":items}), encoding="utf-8")
            return subprocess.run(
                ["dotnet","run","--project",str(PROJECT),"--",
                 "--manifest",str(manifest),"--root",str(folder),
                 "--output",str(target)],
                cwd=REPO, capture_output=True, text=True, timeout=150
            )

        good = run(pairs)
        assert good.returncode == 0, good.stdout + good.stderr
        summary = json.loads(output.read_text(encoding="utf-8"))
        assert summary["protocol"] == "offline-v1"
        assert summary["scoredPairs"] == 4
        assert summary["excludedUnusablePairs"] == 0
        assert summary["evaluation"]["status"] == "insufficient_development_data"
        assert summary["evaluation"]["exploratoryThreshold"] is None
        assert "leftImage" not in output.read_text()
        assert "dev-A" not in output.read_text()
        assert str(folder) not in output.read_text()

        leaky = [dict(p) for p in pairs]
        leaky[2]["leftObjectId"] = "dev-A"
        leaky[2]["rightObjectId"] = "dev-A"
        assert run(leaky).returncode != 0, "Leaked holdout accepted"

        duplicate = [dict(p) for p in pairs]
        duplicate[0]["rightImage"] = "d1a.png"
        assert run(duplicate).returncode != 0, "Identical photo accepted"

        traversal = [dict(p) for p in pairs]
        traversal[0]["rightImage"] = "../outside.png"
        assert run(traversal).returncode != 0, "Path traversal accepted"

        assert run(pairs, manifest).returncode != 0, "Overwriting manifest accepted"
        assert run(pairs, folder.parent / "escaped-aggregate.json").returncode != 0, "Output escape accepted"

        link = folder / "output-link"
        try:
            link.symlink_to(folder, target_is_directory=True)
        except OSError:
            # Windows may disable symlink creation for ordinary user accounts.
            pass
        else:
            assert run(pairs, link / "aggregate.json").returncode != 0, "Linked output accepted"

        print("PASS: offline benchmark, no object leakage, duplicate photos, unsafe input or output paths")


if __name__ == "__main__":
    main()
