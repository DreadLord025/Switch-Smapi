#!/usr/bin/env python3
"""
fetch_reference_assemblies.py — download reference assemblies for building

Downloads the stripped reference assemblies published by StardewModders
(https://github.com/StardewModders/mod-reference-assemblies) into
src/managed/refs/. They contain metadata only (no method bodies) and are used
so Switch-SMAPI and PC mods can be compiled without redistributing or owning a
game install on the build machine.

You can instead point the build at a real legal game dump:
    dotnet build ... /p:StardewSwitchDump=/path/to/game/managed
"""

import argparse
import sys
import urllib.request
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
REFS_DIR = REPO_ROOT / "src" / "managed" / "refs"
BASE_URL = "https://raw.githubusercontent.com/StardewModders/mod-reference-assemblies/main/"

ROOT_FILES = [
    "Stardew Valley.dll",
    "StardewValley.GameData.dll",
    "MonoGame.Framework.dll",
    "xTile.dll",
    "BmFont.dll",
    "CPExtBmFont.dll",
    "GalaxyCSharp.dll",
    "Lidgren.Network.dll",
    "SkiaSharp.dll",
]

INTERNAL_FILES = [
    "0Harmony.dll",
    "Newtonsoft.Json.dll",
    "SMAPI.Toolkit.dll",
    "SMAPI.Toolkit.CoreInterfaces.dll",
    "TMXTile.dll",
]


def download(rel_url: str, dest: Path, force: bool) -> bool:
    if dest.exists() and dest.stat().st_size > 0 and not force:
        print(f"  ok      {dest.relative_to(REPO_ROOT)}")
        return True
    url = BASE_URL + rel_url
    try:
        req = urllib.request.Request(url, headers={"User-Agent": "Switch-SMAPI-fetch/1.0"})
        with urllib.request.urlopen(req, timeout=60) as response:
            data = response.read()
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(data)
        print(f"  fetched {dest.relative_to(REPO_ROOT)} ({len(data)} bytes)")
        return True
    except Exception as exc:  # noqa: BLE001
        print(f"  FAILED  {rel_url}: {exc}", file=sys.stderr)
        return False


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--force", action="store_true", help="Re-download files that already exist")
    args = parser.parse_args()

    ok = True
    for name in ROOT_FILES:
        ok &= download(name, REFS_DIR / name, args.force)
    for name in INTERNAL_FILES:
        ok &= download("smapi-internal/" + name, REFS_DIR / "smapi-internal" / name, args.force)
    if not ok:
        print("Some reference assemblies could not be downloaded.", file=sys.stderr)
        return 1
    print(f"Reference assemblies are ready in {REFS_DIR.relative_to(REPO_ROOT)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
