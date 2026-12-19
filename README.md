# Switch-SMAPI

An Atmosphere custom firmware mod that ports the Stardew Valley Modding API
(SMAPI) surface to the Nintendo Switch, based on **upstream SMAPI 4.5.2**.

> **⚠ Important status note for Stardew Valley 1.6.15.13 (Switch)**
>
> Stardew Valley 1.6.15.13 on Switch is compiled ahead-of-time from C# to
> native C++ by Sickhead's BRUTE and has **no Mono runtime or managed
> assemblies** (`main` + `sdk` NSOs only). The Mono-hook approach used by this
> project therefore cannot load managed mods on that version; the bootstrap
> exits safely without modifying the game. See [docs/AUDIT.md](docs/AUDIT.md)
> for the full analysis, all bugs fixed, and the SMAPI 4.5.2 integration.
>
> The release package is safe to install (no invalid `main.npdm` is bundled and
> the game boots normally), but SMAPI mod support on 1.6.15.13 would require a
> different native approach or RomFS/XNB-only content mods.

## Overview

Switch-SMAPI injects a native ARM64 bootstrap module alongside the game process
at launch (`exefs/subsdk9`). The bootstrap initialises a file logger on the SD
card, scans loaded NSOs for Mono exports, hooks `mono_jit_init_version`, and —
on a Mono-based game build — loads `SwitchSMAPI.dll` from `sdmc:/SMAPI/`,
which discovers mods and initialises them.

The repository also integrates the **official SMAPI 4.5.2 public API**:

- `SMAPI.Toolkit.CoreInterfaces.dll` — upstream interfaces compiled verbatim
  (`IManifest`, `ISemanticVersion`, ...).
- `StardewModdingAPI.dll` — upstream SMAPI 4.5.2 public API surface (interfaces,
  `Mod`, `SButton`, `SemanticVersion`, `Translation`, all events, enums and
  utilities) wired to the internal SwitchSMAPI engine.
- `upstream/SMAPI/` — pristine vendored upstream source snapshot (tag 4.5.2).

## Requirements

| Requirement | Version |
|---|---|
| Nintendo Switch (any model) | — |
| Atmosphere CFW (UltraNX 3.1 R4 / AMS 1.12.3 verified as target) | supports HOS 23.6.0 |
| Stardew Valley (Global / Japan) | tested target 1.6.15.13 (see status note) |
| SD card free space | 50 MB minimum |

**Supported title IDs**

| Region | Title ID |
|---|---|
| Global (most common) | `0100E65002BB8000` |
| Japan | `01009DF004CBC000` |

## Installation

1. Download `SwitchSMAPI-<version>.zip` from Releases (or build it yourself).
2. Power off the Switch and remove the SD card.
3. Extract the archive to the **root** of the SD card, merging folders:
   - `atmosphere/contents/<title-id>/exefs/subsdk9`
   - `SMAPI/` (managed assemblies, `Mods/`, `version.json`)
   - `sdk/` (optional, for mod authors)
4. If you generated a patched `main.npdm` from your own game dump with
   `tools/generate_npdm.py`, place it at
   `atmosphere/contents/<title-id>/exefs/main.npdm` (title-specific!) or pass
   it via `--npdm` to the packager. Do not use the other region's NPDM.
5. Reinsert the SD card, boot Atmosphere and launch Stardew Valley.

### Installing mods

Place each mod's folder (containing `manifest.json` and its DLL) inside:

```
SMAPI/Mods/<ModName>/
```

### Building a package

See [BUILDING.md](BUILDING.md). Quick version:

```bash
python3 tools/fetch_reference_assemblies.py
dotnet build src/managed/SwitchSMAPI.sln --configuration Release
# native (Docker or devkitPro):
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'
python3 tools/package_mod.py --version 1.0.0
```

## Mod development

See [docs/MOD_DEVELOPMENT.md](docs/MOD_DEVELOPMENT.md). PC mods compiled
against SMAPI 4.x resolve `StardewModdingAPI` and
`SMAPI.Toolkit.CoreInterfaces` to the shim assemblies via the engine's
`AssemblyResolve` hook.

## Architecture & audit

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — injection pipeline details.
- [docs/AUDIT.md](docs/AUDIT.md) — bug audit, fixes, optimizations, SMAPI 4.5.2
  integration and known limitations (including the BRUTE/1.6.15.13 finding).

## Project layout

```
Switch-SMAPI/
├── atmosphere/contents/<title-id>/exefs/   subsdk9 deployment + NPDM README
├── src/
│   ├── native/                             ARM64 C++ bootstrap (subsdk9)
│   ├── managed/SwitchSMAPI/                Core C# engine
│   └── compat/
│       ├── StardewModdingAPI/              SMAPI 4.5.2 compat shim
│       └── SMAPI.Toolkit.CoreInterfaces/   upstream core interfaces
├── upstream/SMAPI/                         vendored upstream SMAPI 4.5.2
├── mods/SampleMod/                         reference mod project
├── tools/                                  packaging, NPDM, installer, scripts
└── docs/                                   architecture, mod guide, audit
```

## Compatibility

The managed assemblies target `netstandard2.0` for Mono 6.x compatibility;
reference assemblies for building without a game install are fetched by
`tools/fetch_reference_assemblies.py` from
[StardewModders/mod-reference-assemblies](https://github.com/StardewModders/mod-reference-assemblies).

## Credits

- The SMAPI team (Pathoschild et al.) for the original Stardew Valley Modding API
- The Atmosphere-NX team and UltraNX maintainers for the custom firmware
- The devkitPro project for the ARM64 toolchain
- The Harmony project (pardeike) for the runtime method patching library

## License

MIT License — see [LICENSE](LICENSE). Vendored SMAPI sources retain their own
license (`upstream/SMAPI/LICENSE.txt`).
