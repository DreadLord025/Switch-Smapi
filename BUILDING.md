# Building Switch-SMAPI

This document covers building the native ARM64 bootstrap, the managed C#
engine and the SMAPI 4.5.2 compat shim, and assembling the SD-card package.
Windows, Linux and macOS are supported; Docker is the easiest way to get the
devkitARM/devkitA64 toolchain on Windows.

## Prerequisites

### Managed framework (C#)

- [.NET SDK](https://dotnet.microsoft.com/download) 8.0 or newer (tested with
  .NET SDK 10.0.401).
- `python3` (or `py` on Windows) for the helper scripts.

The projects target `netstandard2.0`.

### Native bootstrap (C++)

Either use the official Docker image (recommended on Windows):

```bash
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'
```

or install [devkitPro](https://devkitpro.org/wiki/Getting_Started) locally with
`switch-dev` (`devkitA64`, `libnx`, `switch-tools`) and run `make` in
`src/native`.

## Build steps

### 1. Fetch reference assemblies (or use a game dump)

The managed projects need Stardew Valley / MonoGame / SMAPI Toolkit reference
assemblies at compile time. Reference assemblies (metadata only) can be
downloaded into the git-ignored `src/managed/refs/`:

```bash
python3 tools/fetch_reference_assemblies.py
```

Alternatively use a legal game dump:

```bash
dotnet build src/managed/SwitchSMAPI.sln --configuration Release \
    /p:StardewSwitchDump=/path/to/switch-game-dump/managed
```

`StardewSwitchDump` must contain `Stardew Valley.dll`, `MonoGame.Framework.dll`,
`xTile.dll`, etc.

### 2. Build the managed solution

```bash
dotnet build src/managed/SwitchSMAPI.sln --configuration Release
```

Outputs:

```
src/managed/SwitchSMAPI/bin/Release/netstandard2.0/
    SwitchSMAPI.dll, SwitchSMAPI.xml, 0Harmony.dll, Newtonsoft.Json.dll, Microsoft.CSharp.dll

src/compat/StardewModdingAPI/bin/Release/netstandard2.0/
    StardewModdingAPI.dll, SMAPI.Toolkit.CoreInterfaces.dll, ...
```

Projects in the solution:

| Project | Output |
|---|---|
| `SwitchSMAPI` | `SwitchSMAPI.dll` — core engine |
| `SMAPI.Toolkit.CoreInterfaces` | `SMAPI.Toolkit.CoreInterfaces.dll` — upstream SMAPI 4.5.2 interfaces |
| `StardewModdingAPI` | `StardewModdingAPI.dll` — SMAPI 4.5.2 compat shim |

The upstream SMAPI 4.5.2 source snapshot lives in `upstream/SMAPI/` and is
compiled directly via links in the csproj files (no separate upstream build).

### 3. Build the native bootstrap

```bash
cd src/native && make          # or the Docker command above
```

Produces `src/native/output/SwitchSMAPI_Bootstrap.nso` (plus `.elf` and `.map`).

### 4. Assemble the SD-card package

```bash
python3 tools/package_mod.py --version 1.0.0
```

Creates `dist/SwitchSMAPI-1.0.0.zip` containing:

- `atmosphere/contents/<title-id>/exefs/subsdk9` for Global and Japan
- `SMAPI/` — managed assemblies, `Mods/README.txt`, `version.json`
- `sdk/` — assemblies for mod authors

No `main.npdm` is bundled by default (an invalid one breaks game launch). To
grant the game process SD-card access, generate one from your own legal dump:

```bash
python3 tools/generate_npdm.py \
    --input /path/to/your/dump/main.npdm \
    --title-id 0100E65002BB8000 \
    --output patched-global-main.npdm

python3 tools/package_mod.py --version 1.0.0 \
    --npdm patched-global-main.npdm --npdm-title-id 0100E65002BB8000
```

## Installing to an SD card

```bash
python3 tools/install.py --sd /Volumes/NO_NAME --zip dist/SwitchSMAPI-1.0.0.zip
# or from a local build:
python3 tools/install.py --sd /media/user/NO_NAME
```

On Windows use `py tools\install.py --sd E:\ --zip dist\SwitchSMAPI-1.0.0.zip`.

## IPS patches (optional / experimental)

`tools/generate_patch.py` can create an Atmosphere IPS patch for a specific NSO
build ID, but its signatures are heuristic and the optional absolute address
requires disabling ASLR. The default bootstrap uses the `subsdk9` module and
does not need an IPS patch.

## CI / automated builds

`.github/workflows/build.yml` builds the native NSO in
`devkitpro/devkita64:latest`, fetches reference assemblies, builds the managed
solution, and packages/uploads the release ZIP on `v*` tags.

## Known limitations

See [docs/AUDIT.md](docs/AUDIT.md): Stardew Valley 1.6.15.13 on Switch is
BRUTE-compiled native C++ without Mono, so the managed loader cannot execute on
that version; the package remains safe to boot.
