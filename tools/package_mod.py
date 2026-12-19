#!/usr/bin/env python3
"""
package_mod.py — Switch-SMAPI release packager

Assembles the SD-card payload ZIP from the built native NSO and managed DLLs.

Usage:
    python3 tools/package_mod.py --version 1.0.0 [--output dist/]
    python3 tools/package_mod.py --version 1.0.0 --npdm /path/to/patched/main.npdm

Expected build artefacts:
    src/native/output/SwitchSMAPI_Bootstrap.nso
    src/managed/SwitchSMAPI/bin/Release/netstandard2.0/SwitchSMAPI.dll
        (+ 0Harmony.dll, Newtonsoft.Json.dll, Microsoft.CSharp.dll)
    src/compat/StardewModdingAPI/bin/Release/netstandard2.0/StardewModdingAPI.dll
        (+ SMAPI.Toolkit.CoreInterfaces.dll)

Payload layout (merge onto SD card root):
    atmosphere/contents/<title-id>/exefs/subsdk9   native bootstrap
    atmosphere/contents/<title-id>/exefs/main.npdm (optional, only with --npdm)
    SMAPI/SwitchSMAPI.dll, StardewModdingAPI.dll, ...   managed assemblies
    SMAPI/Mods/README.txt
    SMAPI/version.json
    sdk/                                mod-author reference assemblies

NOTE: no main.npdm is bundled by default because a valid one can only be
produced from the user's own game dump via tools/generate_npdm.py. Shipping an
invalid placeholder breaks game launch ("Invalid meta").
"""

import argparse
import datetime
import json
import logging
import shutil
import struct
import sys
import zipfile
from pathlib import Path

logging.basicConfig(format="[%(levelname)s] %(message)s", level=logging.INFO)
log = logging.getLogger("packager")

REPO_ROOT    = Path(__file__).resolve().parent.parent
NATIVE_NSO   = REPO_ROOT / "src" / "native" / "output" / "SwitchSMAPI_Bootstrap.nso"
ENGINE_BIN   = REPO_ROOT / "src" / "managed" / "SwitchSMAPI" / "bin" / "Release" / "netstandard2.0"
COMPAT_BIN   = REPO_ROOT / "src" / "compat" / "StardewModdingAPI" / "bin" / "Release" / "netstandard2.0"

DEFAULT_TITLE_IDS = [
    "0100E65002BB8000",   # Stardew Valley — Global
    "01009DF004CBC000",   # Stardew Valley — Japan
]

# Managed assemblies to deploy to sdmc:/SMAPI/
MANAGED_ASSEMBLIES = [
    "SwitchSMAPI.dll",
    "SwitchSMAPI.xml",                  # documentation (optional)
    "StardewModdingAPI.dll",            # SMAPI 4.5.2 compat shim
    "SMAPI.Toolkit.CoreInterfaces.dll", # upstream SMAPI core interfaces
    "0Harmony.dll",
    "Newtonsoft.Json.dll",
    "Microsoft.CSharp.dll",
]

# Assemblies needed by mod authors (SDK folder)
SDK_ASSEMBLIES = [
    "SwitchSMAPI.dll",
    "SwitchSMAPI.xml",
    "StardewModdingAPI.dll",
    "SMAPI.Toolkit.CoreInterfaces.dll",
    "0Harmony.dll",
    "Newtonsoft.Json.dll",
]

REQUIRED_ASSEMBLIES = [a for a in MANAGED_ASSEMBLIES if not a.endswith(".xml")]


def find_assembly(name: str) -> Path | None:
    for directory in (COMPAT_BIN, ENGINE_BIN):
        candidate = directory / name
        if candidate.exists():
            return candidate
    return None


def validate_nso(path: Path) -> bool:
    if not path.exists():
        log.error("Native NSO not found: %s", path)
        log.error("Build it first: cd src/native && make (or via Docker, see BUILDING.md).")
        return False
    with path.open("rb") as handle:
        header = handle.read(4)
    if header != b"NSO0":
        log.error("Not a valid NSO (expected magic NSO0, got %r): %s", header, path)
        return False
    if path.stat().st_size < 0x100:
        log.error("NSO is truncated (%d bytes): %s", path.stat().st_size, path)
        return False
    return True


def check_prerequisites() -> bool:
    ok = validate_nso(NATIVE_NSO)
    if not COMPAT_BIN.exists() and not ENGINE_BIN.exists():
        log.error("Managed build output not found: %s / %s", COMPAT_BIN, ENGINE_BIN)
        log.error("Run 'dotnet build src/managed/SwitchSMAPI.sln --configuration Release' first.")
        return False
    for asm in REQUIRED_ASSEMBLIES:
        found = find_assembly(asm)
        if found is None:
            log.error("Missing managed assembly: %s", asm)
            ok = False
    return ok


def validate_npdm(path: Path) -> bool:
    if not path.exists():
        log.error("NPDM file not found: %s", path)
        return False
    data = path.read_bytes()
    if len(data) < 0x80 or data[:4] != b"META":
        log.error("Not a valid NPDM (expected META header, %d bytes): %s", len(data), path)
        return False
    aci_off, aci_size, acid_off, acid_size = struct.unpack_from("<IIII", data, 0x70)
    if aci_off + aci_size > len(data) or acid_off + acid_size > len(data) or aci_size < 0x38 or acid_size < 0x238:
        log.error("NPDM metadata offsets are invalid: %s", path)
        return False
    return True


def make_layout(staging: Path, version: str, title_ids: list[str],
                npdm: Path | None, npdm_title_id: str) -> None:
    """Build the SD card directory layout in the staging directory."""

    for title_id in title_ids:
        exefs_dir = staging / "atmosphere" / "contents" / title_id / "exefs"
        exefs_dir.mkdir(parents=True, exist_ok=True)

        # Native bootstrap → subsdk9 (loaded as an additional NSO module)
        log.info("Copying NSO -> exefs/subsdk9 for %s", title_id)
        shutil.copy2(NATIVE_NSO, exefs_dir / "subsdk9")

        if npdm is not None and title_id == npdm_title_id:
            log.info("Copying patched NPDM -> exefs/main.npdm for %s", title_id)
            shutil.copy2(npdm, exefs_dir / "main.npdm")

    # Managed assemblies → sdmc:/SMAPI/ (the path the native bootstrap and
    # Program.cs actually read on the Switch filesystem)
    smapi_dir = staging / "SMAPI"
    smapi_dir.mkdir(parents=True, exist_ok=True)
    for asm in MANAGED_ASSEMBLIES:
        src = find_assembly(asm)
        if src is not None:
            log.info("Copying %s -> SMAPI/", asm)
            shutil.copy2(src, smapi_dir / asm)
        elif not asm.endswith(".xml"):
            log.warning("Optional managed assembly missing: %s", asm)

    version_info = {
        "version":    version,
        "build_date": datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat(),
        "title_ids":  title_ids,
        "npdm_included": npdm is not None,
    }
    (smapi_dir / "version.json").write_text(json.dumps(version_info, indent=2))

    # Mods placeholder directory
    mods_dir = smapi_dir / "Mods"
    mods_dir.mkdir(parents=True, exist_ok=True)
    (mods_dir / "README.txt").write_text(
        "Place mod folders here. Each folder must contain a manifest.json\n"
        "and the mod DLL named by EntryDll.\n")

    # SDK folder (for mod authors)
    sdk_dir = staging / "sdk"
    sdk_dir.mkdir(parents=True, exist_ok=True)
    for asm in SDK_ASSEMBLIES:
        src = find_assembly(asm)
        if src is not None:
            shutil.copy2(src, sdk_dir / asm)


def create_zip(staging: Path, out_path: Path) -> None:
    log.info("Creating archive: %s", out_path)
    with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for file in sorted(staging.rglob("*")):
            if file.is_file():
                arcname = file.relative_to(staging).as_posix()
                zf.write(file, arcname)
                log.debug("  + %s", arcname)
    log.info("Archive size: %.2f MB", out_path.stat().st_size / 1_048_576)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--version", required=True, help="Release version string (e.g. 1.0.0)")
    parser.add_argument("--output", default="dist", help="Output directory (relative to repo or absolute)")
    parser.add_argument("--title-ids", default=",".join(DEFAULT_TITLE_IDS),
                        help="Comma-separated title IDs to package for")
    parser.add_argument("--npdm", default=None,
                        help="Optional valid patched main.npdm produced by tools/generate_npdm.py")
    parser.add_argument("--npdm-title-id", default=DEFAULT_TITLE_IDS[0],
                        help="Title ID that the supplied --npdm belongs to")
    parser.add_argument("--skip-checks", action="store_true",
                        help="Skip prerequisite checks (for CI with partial builds)")
    args = parser.parse_args()

    title_ids = [t.strip().upper() for t in args.title_ids.split(",") if t.strip()]
    if not title_ids:
        log.error("No title IDs specified")
        return 1

    if not args.skip_checks and not check_prerequisites():
        return 1

    npdm_path: Path | None = None
    if args.npdm:
        npdm_path = Path(args.npdm)
        if not validate_npdm(npdm_path):
            return 1
        if args.npdm_title_id.upper() not in title_ids:
            log.error("--npdm-title-id %s is not in the packaged title IDs %s",
                      args.npdm_title_id, title_ids)
            return 1

    out_dir = Path(args.output)
    if not out_dir.is_absolute():
        out_dir = REPO_ROOT / out_dir
    out_dir.mkdir(parents=True, exist_ok=True)
    out_zip = out_dir / f"SwitchSMAPI-{args.version}.zip"

    staging = out_dir / "staging"
    if staging.exists():
        shutil.rmtree(staging)
    staging.mkdir(parents=True)

    try:
        make_layout(staging, args.version, title_ids, npdm_path, args.npdm_title_id.upper())
        create_zip(staging, out_zip)
    finally:
        shutil.rmtree(staging, ignore_errors=True)

    if npdm_path is None:
        log.warning("No main.npdm bundled: the game boots normally, but the bootstrap cannot "
                    "mount the SD card and will stop after logging to svc debug output.")
        log.warning("Generate one from your own dump with tools/generate_npdm.py and re-run with --npdm.")
    log.info("Package ready: %s", out_zip)
    return 0


if __name__ == "__main__":
    sys.exit(main())
