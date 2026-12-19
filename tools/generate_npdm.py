#!/usr/bin/env python3
"""
generate_npdm.py — Switch-SMAPI NPDM permission patcher

Reads an original main.npdm from a legally owned game dump, grants the
filesystem access flags needed by Switch-SMAPI, and writes a patched NPDM for
Atmosphere's exefs override (`atmosphere/contents/<title-id>/exefs/main.npdm`).

Usage:
    python3 tools/generate_npdm.py \\
        --input  /path/to/original/main.npdm \\
        --title-id 0100E65002BB8000 \\
        --output atmosphere/contents/0100E65002BB8000/exefs/main.npdm

Layout reference: https://switchbrew.org/wiki/NPDM

Meta (0x00..0x7F)
    0x00  magic "META"
    ...
    0x70  aci_offset  (u32)
    0x74  aci_size    (u32)
    0x78  acid_offset (u32)
    0x7C  acid_size   (u32)

Acid (at acid_offset)
    +0x000  RSA-2048 signature (0x100 bytes)
    +0x100  RSA-2048 modulus   (0x100 bytes)
    +0x200  "ACID" data:
              +0x00 magic "ACID"
              +0x04 size (u32)
              +0x0C flags (u32)
              +0x10 program_id_min (u64)
              +0x18 program_id_max (u64)
              +0x20 fac_offset (u32, relative to acid_offset)
              +0x24 fac_size   (u32)
              ...
    FacAccessControl (at acid_offset + fac_offset):
              +0x00 version (u8)
              +0x04 FsAccessFlag (u64)

Aci (at aci_offset)
    +0x00 magic "ACI0"
    +0x20 fac_offset (u32, relative to aci_offset)
    +0x24 fac_size   (u32)
    FacAccessControl (at aci_offset + fac_offset):
              +0x00 version (u8)
              +0x04 FsAccessFlag (u64)

FS permissions are computed as (ACI0 & ACID). Setting the bits in both is
required. On retail (non-debug) the flags are only tested with a mask, so bit
21 (SdCard) is sufficient to allow mounting the SD card read/write, and bit 0
(ApplicationInfo) keeps MountContent* access working.
"""

import argparse
import logging
import struct
import sys
from pathlib import Path

logging.basicConfig(format="[%(levelname)s] %(message)s", level=logging.INFO)
log = logging.getLogger("npdm")

NPDM_MAGIC = b"META"
ACID_MAGIC = b"ACID"
ACI0_MAGIC = b"ACI0"

FS_ACCESS_APPLICATION_INFO = 1 << 0   # MountContent* accessible
FS_ACCESS_SD_CARD          = 1 << 21  # CanMountSdCard

REQUIRED_FLAGS = FS_ACCESS_APPLICATION_INFO | FS_ACCESS_SD_CARD

META_HEADER_SIZE = 0x80
ACID_SIGNATURE_SIZE = 0x100
ACID_MODULUS_SIZE = 0x100
ACID_DATA_OFFSET = ACID_SIGNATURE_SIZE + ACID_MODULUS_SIZE


class NpdmError(Exception):
    pass


def _check_subregion(data_size: int, base_name: str, offset: int, size: int, minimum: int) -> None:
    if offset == 0 or size < minimum or offset + size > data_size:
        raise NpdmError(
            f"{base_name} subregion out of bounds (offset=0x{offset:X}, size=0x{size:X}, "
            f"minimum=0x{minimum:X}, total=0x{data_size:X})"
        )


def patch_fac_flags(data: bytearray, fac_abs: int, fac_size: int, label: str) -> int:
    if fac_size < 0x0C:
        raise NpdmError(f"{label}: FAC too small (0x{fac_size:X})")
    if fac_abs + fac_size > len(data):
        raise NpdmError(f"{label}: FAC extends past EOF")
    version = data[fac_abs]
    if version == 0:
        raise NpdmError(f"{label}: FAC version is 0")

    flags_pos = fac_abs + 4
    (existing,) = struct.unpack_from("<Q", data, flags_pos)
    updated = existing | REQUIRED_FLAGS
    struct.pack_into("<Q", data, flags_pos, updated)
    log.info("%s FsAccessFlag: 0x%016X -> 0x%016X (added 0x%016X)",
             label, existing, updated, updated ^ existing)
    return updated


def patch_npdm(data: bytearray, title_id: str) -> bytearray:
    if len(data) < META_HEADER_SIZE:
        raise NpdmError(f"NPDM too small ({len(data)} bytes, expected >= 0x80)")
    if bytes(data[:4]) != NPDM_MAGIC:
        raise NpdmError(f"Not an NPDM file (magic={bytes(data[:4])!r})")

    aci_offset, aci_size, acid_offset, acid_size = struct.unpack_from("<IIII", data, 0x70)
    log.info("ACI0: offset=0x%X size=0x%X", aci_offset, aci_size)
    log.info("ACID: offset=0x%X size=0x%X", acid_offset, acid_size)

    _check_subregion(len(data), "ACI0", aci_offset, aci_size, 0x38)
    _check_subregion(len(data), "ACID", acid_offset, acid_size, ACID_DATA_OFFSET + 0x38)

    # ── Validate ACI0 ────────────────────────────────────────────────────────
    if bytes(data[aci_offset:aci_offset + 4]) != ACI0_MAGIC:
        raise NpdmError(f"ACI0 magic mismatch at 0x{aci_offset:X}: {bytes(data[aci_offset:aci_offset + 4])!r}")
    aci_fac_offset, aci_fac_size = struct.unpack_from("<II", data, aci_offset + 0x20)

    # ── Validate ACID ────────────────────────────────────────────────────────
    acid_data = acid_offset + ACID_DATA_OFFSET
    if bytes(data[acid_data:acid_data + 4]) != ACID_MAGIC:
        raise NpdmError(f"ACID magic mismatch at 0x{acid_data:X}: {bytes(data[acid_data:acid_data + 4])!r}")
    acid_program_id_min, acid_program_id_max = struct.unpack_from("<QQ", data, acid_data + 0x10)
    acid_fac_offset, acid_fac_size = struct.unpack_from("<II", data, acid_data + 0x20)
    log.info("ACID program id range: 0x%016X - 0x%016X", acid_program_id_min, acid_program_id_max)

    log.info("Patching for title %s", title_id)

    # ── Patch FsAccessFlag in both FACs (final permissions = ACI0 & ACID) ─────
    patch_fac_flags(data, acid_offset + acid_fac_offset, acid_fac_size, "ACID")
    patch_fac_flags(data, aci_offset + aci_fac_offset, aci_fac_size, "ACI0")

    return data


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--input", required=True,
                        help="Path to the original main.npdm from a legal game dump")
    parser.add_argument("--title-id", default="0100E65002BB8000",
                        help="Title ID the NPDM belongs to (for log output)")
    parser.add_argument("--output", required=True,
                        help="Output path for the patched main.npdm")
    args = parser.parse_args()

    src = Path(args.input)
    if not src.exists():
        log.error("Input NPDM not found: %s", src)
        return 1

    data = bytearray(src.read_bytes())
    log.info("Loaded NPDM: %s (%d bytes)", src, len(data))

    try:
        patched = patch_npdm(data, args.title_id)
    except NpdmError as e:
        log.error("NPDM patch failed: %s", e)
        return 1

    dst = Path(args.output)
    dst.parent.mkdir(parents=True, exist_ok=True)
    dst.write_bytes(patched)
    log.info("Wrote patched NPDM to %s", dst)
    log.warning("Keep this file title-specific: do not copy the Global NPDM into the Japan title folder.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
