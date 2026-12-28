# Switch-SMAPI

**English** | [Русский](README.ru.md) | [Українська](README.uk.md) | [中文](README.zh.md)

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Upstream SMAPI](https://img.shields.io/badge/upstream%20SMAPI-4.5.2-green.svg)](https://github.com/Pathoschild/SMAPI)
[![Target](https://img.shields.io/badge/target-Switch%20V2%20(Mariko)%20%7C%20HOS%2023.6.0-red.svg)](#target-environment)

> **Fork notice**
> This repository is a fork of [jackson-72811/Switch-Smapi](https://github.com/jackson-72811/Switch-Smapi) maintained by
> [DreadLord025](https://github.com/DreadLord025/Switch-Smapi). It was originally developed and tested for a
> **Nintendo Switch V2 (Mariko)** console on the **23.6.0** firmware with the **UltraNX 3.1 R4**
> (Atmosphere 1.12.3 based) CFW, against **Stardew Valley 1.6.15.13** (Global `0100E65002BB8000` / Japan
> `01009DF004CBC000`). It is now **reworked as an embedded plugin for the
> [StardewMAPI-nx](https://github.com/DreadLord025/StardewMAPI-nx) utility**, not just a parallel Atmosphere
> `exefs/subsdk9` module. See [Embedded plugin mode](#embedded-plugin-mode).

## Why this fork exists

The original Switch-Smapi project tried to inject a native ARM64 bootstrap as `subsdk9`, hook Mono and load
SMAPI + managed mods into the official Switch game. During our audit we proved that **Stardew Valley 1.6.15.13
on Switch is compiled to native C++ by Sickhead's BRUTE and contains no Mono runtime or managed assemblies**
(`main` + `sdk` NSOs only). On that build the bootstrap can only exit safely after logging; it cannot load
SMAPI mods.

This fork keeps and improves the useful work:

- a full audit of the original loader (~20 real bugs fixed, including a plain-text placeholder `main.npdm`,
  wrong MOD0 magic, broken code-patching permissions, broken managed build and packaging);
- the **upstream SMAPI 4.5.2 public API** vendored and compiled into a compatible `StardewModdingAPI.dll` shim
  plus verbatim `SMAPI.Toolkit.CoreInterfaces.dll`;
- native hook engine, NPDM patcher, packaging/installer tooling and documentation;
- a clean interface to be consumed as an **embedded plugin** by StardewMAPI-nx.

For actually running SMAPI mods on a Switch, use **StardewMAPI-nx**: it builds a homebrew NRO from the user's
own desktop Stardew Valley 1.6.15.x copy with Mono AOT, MonoGame DesktopVK + Mesa NVK (Vulkan) and mods baked
in ahead of time. This repository supplies its embedded SMAPI compatibility layer and mod semantics.

Included with **StardewMAPI-nx 1.1.0 (stable)**, the embedded slice also brings dirty-tracked watchers, incremental inventory/chest snapshots, leaner event raising, repeated mod-error throttling (identical failures logged once per 10 s) and the opt-in update/handler profiler.

## Target environment

| Item | Value |
|---|---|
| Console | Nintendo Switch V2 (Mariko) |
| Firmware | HOS 23.6.0 |
| CFW | UltraNX 3.1 R4 (Atmosphere 1.12.3 based, SDMMC patch) |
| Game | Stardew Valley 1.6.15.13 (Global `0100E65002BB8000`, Japan `01009DF004CBC000`) |
| Official game build | BRUTE C++ `main` (build ID `e7f845093e8cbc68dacf011ccb620d66`) |

## Upstream SMAPI 4.5.2

Upstream [SMAPI](https://github.com/Pathoschild/SMAPI) tag **4.5.2** (commit `821167e5c511bf3a2d98f604e5e838561c469219`)
is vendored under `upstream/SMAPI/` and integrated as follows:

- `src/compat/SMAPI.Toolkit.CoreInterfaces/` compiles the upstream interface files verbatim into
  `SMAPI.Toolkit.CoreInterfaces.dll` (4.5.2.0).
- `src/compat/StardewModdingAPI/` compiles the upstream 4.5.2 public API surface (`IModHelper`, `Mod`,
  `SButton`, `SemanticVersion`, `Translation`, events, enums, utilities) and adapters wired to the internal
  engine; `0Harmony.dll` is the upstream runtime build.
- `src/managed/SwitchSMAPI/` is the core engine (mod loader, registry, events, input, content/data/translation
  helpers, platform emulation, logging).

## Bug audit highlights

Full report: [docs/AUDIT.md](docs/AUDIT.md). Key fixes:

- Removed invalid plain-text `main.npdm` placeholder (would make Horizon reject game launch).
- Fixed NPDM patcher offsets and FsAccessFlag bits (verified against `npdmtool` output).
- Fixed MOD0 magic (`0x30444F4D`), module enumeration and export lookup bounds.
- Replaced bogus `svcSetMemoryAttribute` code patching with RW alias via `svcMapProcessMemory` + process
  handle, cache flush, and relocatable-prologue validation; stub pool moved to `.text`.
- Fixed native build (`-fPIE`, `ELF2NSO`, dynamic relocations) and managed build (XNA references,
  netstandard2.0 polyfills, `0Harmony` runtime copy).
- Fixed packaging paths (`sdmc:/SMAPI/`), included `StardewModdingAPI.dll` / CoreInterfaces, safe release ZIP.
- Fixed mod dependency resolution/cycles/duplicates, assembly resolver, taint checks, logging rotation,
  input polling, reflection ambiguity, event allocations and more.

## Repository layout

```
Switch-Smapi/
├── atmosphere/                       Atmosphere folder placeholders (legacy mode only)
├── src/
│   ├── native/                       ARM64 C++ bootstrap (legacy Atmosphere module)
│   ├── managed/SwitchSMAPI/          Core C# engine
│   └── compat/
│       ├── StardewModdingAPI/        SMAPI 4.5.2 compat shim
│       └── SMAPI.Toolkit.CoreInterfaces/  Upstream core interfaces
├── upstream/SMAPI/                   Vendored upstream SMAPI 4.5.2 source
├── docs/AUDIT.md, ARCHITECTURE.md    Audit report and architecture
├── tools/                            Packager, installer, NPDM patcher, helpers
└── mods/SampleMod/                   Sample Switch-SMAPI mod
```

## Building

Requirements: .NET SDK 8+ (tested with 10.0.401), Python 3, Docker or devkitPro devkitA64 for native builds.

```bash
# 1. Reference assemblies for compilation (metadata only)
python3 tools/fetch_reference_assemblies.py

# 2. Managed engine + SMAPI 4.5.2 compat
dotnet build src/managed/SwitchSMAPI.sln --configuration Release

# 3. Native bootstrap (Docker)
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'

# 4. Optional release ZIP (legacy Atmosphere layout)
python3 tools/package_mod.py --version 1.0.0
```

See [BUILDING.md](BUILDING.md) for full instructions and NPDM generation from your own dump.

## Embedded plugin mode

In **StardewMAPI-nx** this repository is included as git submodule `external/Switch-Smapi`.
The embedded profile consumes:

- `StardewModdingAPI.dll`, `SMAPI.Toolkit.CoreInterfaces.dll`, `0Harmony.dll`, `Newtonsoft.Json.dll`;
- manifest/semantic-version rules and mod-loader semantics;
- metadata for the offline IL patcher (Harmony patches applied before AOT).

Atmosphere-specific parts (`src/native` subsdk9 bootstrap, `main.npdm`, IPS patch generator, `exefs` layout,
Atmosphere `tools/package_mod.py` / `install.py`) are **not** used in embedded mode; the StardewMAPI-nx host
launcher, Mono AOT toolchain and offline patcher replace them. Planned profile/export details are documented
in the parent repository (`docs/research/switch-smapi-embedded.md`).

## License

MIT — see [LICENSE](LICENSE). Vendored SMAPI retains its own license (`upstream/SMAPI/LICENSE.txt`).

## Acknowledgements

Special thanks to everyone whose work made this project possible:

- **Eric "ConcernedApe" Barone** and the Stardew Valley team — for Stardew Valley itself, one of the most
  beloved games ever made.
- **Pathoschild and the SMAPI contributors** — for the original Stardew Modding API, its documentation,
  toolkit and mod ecosystem.
- **The original Switch-Smapi author (jackson-72811)** — for the initial Switch port scaffolding and ideas.
- **Sickhead Games** — for MonoGame console ports and BRUTE; their work powers the official Switch version
  even though this project does not use their proprietary tools.
- **The MonoGame team** — for the open-source framework and DesktopVK/Vulkan backend.
- **The Atmosphere-NX team and UltraNX (redraz)** — for the CFW that makes homebrew and this research possible.
- **devkitPro, libnx, switch-tools, Mesa/NVK and SDL2 contributors** — for the open homebrew toolchain.
- **Andreas Pardeike (pardeike) and Harmony/MonoMod contributors** — for the runtime patching library.
- **exelix11 (mono-nx) and JohnUzoka (mono-nx / terrabuilder-nx)** — for proving .NET games can run on Switch
  homebrew through Mono AOT.
- **StardewModders (mod-reference-assemblies)** — for publishable reference assemblies used in CI builds.
- All mod authors and testers in the Stardew Valley and Switch homebrew communities.

Thank you for your work! ❤️
