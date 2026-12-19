This folder intentionally contains no main.npdm.

The original placeholder that used to live here was plain text, not a valid
NPDM binary, and would have made Horizon reject the program ("Invalid meta").

If you want the bootstrap to be able to mount the SD card (for logs and the
managed assemblies), generate a patched main.npdm from your own legally dumped
copy of the game:

    python3 tools/generate_npdm.py \
        --input /path/to/your/dump/main.npdm \
        --title-id 0100E65002BB8000 \
        --output atmosphere/contents/0100E65002BB8000/exefs/main.npdm

Then pass it to the packager:

    python3 tools/package_mod.py --version 1.0.0 --npdm <patched main.npdm>

Do not copy the Global NPDM into the Japan title folder (01009DF004CBC000).
