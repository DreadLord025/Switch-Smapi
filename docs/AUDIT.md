# Switch-SMAPI Audit, Fixes and Integration Report

Date: 2026-12-19
Target: Stardew Valley 1.6.15.13 (Global `0100E65002BB8000`), HOS 23.6.0,
UltraNX 3.1 R4 (Atmosphere 1.12.3 based), game build ID `e7f845093e8cbc68dacf011ccb620d66`.

## 1. Fundamental finding (read this first)

**Stardew Valley 1.6.15.13 on Nintendo Switch does not contain Mono or managed
assemblies.** The Switch port is built by Sickhead's BRUTE compiler, which
translates the C# game code (and MonoGame) ahead-of-time to native C++ inside
the `main` NSO. The game process only has two NSOs (`main` and `sdk`), no
`rtld` module, no `mono_jit_init_version` and no `Stardew Valley.dll`.

Evidence (public reverse-engineering profile of this exact update):

- https://github.com/seedds/nxnative/blob/main/dm/games/0100E65002BB8000/README.md
  ("MonoGame for the Switch ... its C# compiled to C++ by Sickhead's BRUTE into
  `main` ... with a Boehm collector ... Modules `main` and `sdk` only.")
- https://github.com/seedds/nxnative/blob/main/dm/games/0100E65002BB8000/game.tsv
  (update `1.6.15.13 = v1310720`, `main=e7f845093e8cbc68dacf011ccb620d66`,
  `sdk=c3c9bfaa757a1a23dc892ea38ab032b5`).

Consequences for Switch-SMAPI:

1. `mono_hook_resolve()` cannot find any Mono exports on 1.6.15.13. The
   bootstrap logs `No Mono symbols resolved` and returns without touching the
   game — this is the safe path.
2. Even if exports existed, loading `SwitchSMAPI.dll` / PC mods requires a Mono
   runtime in-process, which this game build does not ship.
3. Adding `exefs/subsdk9` to a game that has no `rtld`/subsdk loader also means
   nothing is guaranteed to relocate or run `.init_array` of the extra module.
   This is a second independent blocker for the current design on this title.

Therefore the built package is **installable and safe** (it does not break game
launch), but it cannot provide SMAPI mod support for Stardew Valley 1.6.15.13
without a completely different approach (e.g. ARM64 native patching of the
BRUTE-compiled binary, or RomFS-only XNB content mods). The SMAPI 4.5.2 API
compatibility work below is still useful if a Mono-based Switch build is ever
targeted, and for code-shape compatibility.

## 2. Critical bugs found and fixed

| # | Area | Bug | Fix |
|---|---|---|---|
| 1 | Atmosphere install | `atmosphere/contents/0100E65002BB8000/exefs/main.npdm` was a 585-byte plain-text placeholder, not an NPDM. Copying it to the SD card makes Horizon reject the program (`Invalid meta`). | Removed the placeholder, added `README.txt` in both `exefs/` folders, and the packager no longer ships an NPDM unless a validated `--npdm` is explicitly supplied. |
| 2 | `tools/generate_npdm.py` | Read Meta offsets at 0x80/0x88 (actual: ACI 0x70, ACID 0x78), patched ACI FAC at offset +0 instead of +4, set bit 19 (SettingsControl) instead of bit 0 (ApplicationInfo), ignored ACID FAC (final permissions are ACI & ACID). Result: corrupt NPDM. | Rewritten against the NPDM spec: parses META 0x70/0x78, validates ACID at `acid_offset + 0x200` and "ACI0", patches `FsAccessFlag` (u64 at FAC+4) in both ACI and ACID with bits 0 (ApplicationInfo) and 21 (SdCard). Verified with an `npdmtool`-generated NPDM. |
| 3 | `src/native/elf_utils.cpp` | `MOD0_MAGIC` was `0x304F444D` ("MDO0"), not `0x30444F4D` ("MOD0"); module enumeration always returned 0 modules. | Corrected magic; added bounded MOD0 validation via `svcQueryMemory`; removed duplicate-module risk. |
| 4 | `src/native/hook.cpp` | `svcSetMemoryAttribute(addr, size, MemAttr_IsUncached, 0)` only toggles the uncached attribute (BIT(3)), it never makes RX code writable. Patching would fault. `hook_make_rx` passed mask 0 (no-op). | Replaced with a temporary RW alias created by `svcMapProcessMemory` using our own process handle (Mesosphere `InfoType_MesosphereCurrentProcess`, with the IPC relay fallback), cache flush/invalidate, then unmap. |
| 5 | `src/native/hook.cpp` | Trampoline stub pool lived in `.bss` (NX). Writing it (or target code) would fault. No prologue validation; misaligned target could fault on the literal load. | Stub pool moved into `.text.smapi_stub_pool` (RX, page aligned); refuses non-8-aligned targets and prologues with PC-relative/branch instructions; all code writes go through the RW alias. |
| 6 | `src/native/Makefile` | Missing `-fPIE` caused text relocations → link error "read-only segment has dynamic relocations". `ELF2NSO` was never defined, so the NSO rule tried to execute the ELF (qemu SIGILL). | Added `-fPIE` to `ARCH`; defined `ELF2NSO ?= $(DEVKITPRO)/tools/bin/elf2nso`. Native build now links and converts to NSO. |
| 7 | `src/native/mono_hook.cpp` | Static pointer arrays (`k_symbols`, `SMAPI_PATHS`) created dynamic relocations in read-only data (link failure). Pattern mask was all 0xFF (all wildcards → matches address 0). Symbol scan stopped at the first module that contained `mono_jit_init_version`. Managed arg array was half-initialised (array element never set, MonoString leaked). | Removed all static pointer tables (explicit macro calls / sequential path checks). Mask fixed to 0x00. Scan continues until all symbols are resolved. `SmapiMain` is invoked with a null argument array (the method does not use it). |
| 8 | Managed build | `SwitchSMAPI.csproj` referenced MonoGame/XNA types without a MonoGame reference → 82 compile errors. netstandard2.0 incompatibilities: `System.Range`/`Index` (`[..]`), `HashCode.Combine`, implicit operator in interface (`ITranslationHelper.Translation`), `StringSplitOptions.TrimEntries`, `KeyValuePair.Deconstruct`, `Dictionary.TryAdd`, C# 12 features. | Added `src/Directory.Build.props` with game reference path fallback; added MonoGame/xTile/BmFont refs; replaced ranges with `Substring`, manual hash code, `Translation` abstract class, polyfills (attributes, `IReadOnlySet`, deconstruct/TryAdd) and patched `Keybind` copy; LangVersion latest. Solution now builds with 0 errors. |
| 9 | Packaging / runtime paths | Managed DLLs were copied only to `atmosphere/contents/<tid>/romfs/SMAPI/`, while native code and `Program.cs` look in `sdmc:/SMAPI/` (`romfs:` devoptab is not mounted inside a game process). `StardewModdingAPI.dll` was never packaged at all. `0Harmony.dll` was expected in build output but Lib.Harmony NuGet has only a reference assembly for netstandard2.0. | Packager now deploys all managed assemblies to `SMAPI/` on the SD root (matching `Program.cs` / native search paths), includes `StardewModdingAPI.dll`, `SMAPI.Toolkit.CoreInterfaces.dll`, `0Harmony.dll` (upstream SMAPI's runtime copy), `Newtonsoft.Json.dll`, `Microsoft.CSharp.dll`; validates NSO magic and optional NPDM. |
| 10 | `ModLoader.OnAssemblyResolve` | Only resolved `StardewModdingAPI`; did not resolve `SMAPI.Toolkit.CoreInterfaces` (type identity of `IManifest`/`ISemanticVersion` in SMAPI 4.x) or mod-bundled dependencies; subscribed on every call. | Single subscription, lock-protected, caches both shim assemblies, probes requesting assembly's folder for mod-local dependencies. |
| 11 | `ModLoader.ResolveDependencyOrder` | Duplicate UniqueID crashed ToDictionary and aborted the whole mod load; cycle handling and skip propagation were wrong (mods loaded even when a required dependency was skipped or failed). | Rewritten with duplicate detection, 3-state DFS cycle detection, and propagation of required dependency failures. |
| 12 | `ModLoader` | `GetExportedTypes()` can throw `ReflectionTypeLoadException` and abort all mods; one mod exception could abort the loop; duplicate registration still called `Entry`; `EntryDll` could escape the mod folder. | Per-mod try/catch, partial type recovery, safe path check, duplicate skip before `Entry`, unwrap `TargetInvocationException`, sorted discovery, guarded directory enumeration. |
| 13 | `ModManifest.Resolve` | Dependency `MinimumVersion` was only resolved via Json.NET callback; explicit resolution added for reliability. |
| 14 | Event system | Every tick allocated event args even with nobody subscribed; OneSecond events fired at tick 0. | Null-check before constructing args; OneSecond requires `ticks > 0`. |
| 15 | Logging | `MAX_FILE_BYTES` constant was never used (no rotation); every line flushed to SD (wear/stutter); `LogOnce` HashSet was not thread-safe. | Implemented 10 MB rotation, buffered writes with immediate flush on Warn/Error/Alert, flush every 16 lines, locked `LogOnce`, removed per-line `Console.Error` for normal levels. |
| 16 | `InputHelper` | `GetPressedGamepadButtons` enumerated `Enum.GetValues` and called `GamePad.GetState` for every value on every tick; mouse X1/X2 unsupported; mapping checks could misclassify values. | Uses the once-per-tick `_curGamepad` state and fixed map; checks mouse buttons first; added X1/X2. |
| 17 | `Reflector` | `Type.GetMethod`/`GetProperty` threw `AmbiguousMatchException` on overloads; private fields in base types were not found. | Hierarchy search with ambiguity fallback and caching retained. |
| 18 | `ContentHelper` | Reflection lookup of `ContentManager.Load<T>` and `IAssetEditor` methods on every call; `ProxyList.Count`/`Contains` allocated; string/byte assets failed via JSON path; `TargetInvocationException` not unwrapped. | Cached `MethodInfo`s, snapshot iteration, allocation-free Count/Contains, direct string/byte[] load, inner-exception unwrap. |
| 19 | `GamePatcher` | One failed Harmony patch aborted all remaining patches; active menu patch used non-existent method name; tick order off by one; draw callbacks had no exception isolation. | `RunPatch` isolation per group, property-setter detection for `activeClickableMenu`, cached `timeOfDay` lookup, tick incremented before `UpdateTicked`, isolated draw callbacks. |
| 20 | `SemanticVersion` | Prerelease comparison used ordinal string order (wrong per SemVer: `alpha.10` vs `alpha.2`); `HashCode.Combine` missing on netstandard2.0. | Numeric/alphanumeric identifier comparison per SemVer 2.0; manual hash code. |
| 21 | Native cleanup | Destructor called `fsdevUnmountAll()`, which can unmount devices the game itself uses. | Unmounts only `"sdmc"`. |
| 22 | Tools | `install.py install_from_repo` referenced `dist/staging` that `package_mod.py` always deletes → always failed; dry-run printed nothing; only checked Global title. | Builds a temporary layout from local build, checks both title IDs and `SMAPI/SwitchSMAPI.dll`, useful dry-run listing. `generate_patch.py` now converts match address to uncompressed NSO file offset and validates segment bounds. CI workflow updated to fetch refs, build the whole solution, package and upload. |
| 23 | SMAPI integration | Compat shim was not compatible with SMAPI 4.x: wrong interface identity (IManifest inside StardewModdingAPI instead of SMAPI.Toolkit.CoreInterfaces), missing `ConsoleCommands`/`ContentPacks`/`ModRegistry`, outdated event args and `IMod`/`Mod`, missing events (`AssetRequested`, `RenderingStep`, `ButtonsChanged`, etc.), SButton names/values mismatched. | See section 3. |

## 3. Upstream SMAPI 4.5.2 integration

- Vendored pristine upstream tag `4.5.2` source (commit `821167e5c511bf3a2d98f604e5e838561c469219`) under `upstream/SMAPI/` with license and `upstream/README.md`.
- Added `src/compat/SMAPI.Toolkit.CoreInterfaces` compiling upstream 4 files verbatim into `SMAPI.Toolkit.CoreInterfaces.dll` (version 4.5.2.0) so `IManifest`, `IManifestDependency`, `IManifestContentPackFor`, `ISemanticVersion` have the correct assembly identity.
- `StardewModdingAPI.dll` (version 4.5.2.0) now compiles upstream public API sources verbatim: top-level API files (`IModHelper`, `IMod`, `Mod`, `SButton`, `SemanticVersion`, `Translation`, all content/data/reflection/multiplayer interfaces), `Events/*`, `Enums/*`, `Utilities/*` (Keybind/KeybindList patched only for netstandard2.0 `StringSplitOptions.TrimEntries`), plus upstream Toolkit `SemanticVersion`/`SemanticVersionReader`/`Platform`/`PathUtilities` and `SParseException`.
- Minimal shims replace only engine-bound files: `Context`, `Constants`, `LogLevel`, `GamePlatform` (+Switch value), `Framework.SCore`, `SInputState`, `SGame`, `IModMetadata`, `AssetLoadOperation/AssetEditOperation`, `ModMessageModel`, `JsonHelper`, `VerboseLogStringHandler`, `AssetsInvalidatedEventArgs`, `ModMessageReceivedEventArgs`.
- Compat adapters were rewritten against the 4.5.2 interfaces and wired to the internal engine (`SmapiModHelper`, `SmapiModEvents`, content/data/input/translation/reflection/multiplayer/command helpers, manifest adapter). A test PC mod using `Mod`, `IModHelper`, `GameLoop`/`Input`/`Content`/`Player`/`World`/`Display` events, `Keybind`, `ReadConfig`, `IAssetName`, `Translation` compiles against the shim (verified, `PcModTest.dll`).
- `0Harmony.dll` runtime binary is the one bundled with upstream SMAPI 4.5.2 (compile-time reference remains Lib.Harmony.Ref 2.3.3, since the upstream binary targets a newer runtime).

## 4. Optimizations

- Native: single module scan, pattern scan early-first-byte reject, bounded hash lookups, process handle cached, code patching uses one page alias per write, log path checks, removed dynamic relocations.
- Managed: event args allocation skipped with no subscribers; SD logging buffered/rotated; InputHelper uses captured state once per tick; reflection caches for content load and editors; allocation-free proxy list checks; tick/reflection caches; semantic version comparison without allocations beyond split.
- Tools: packager validates artifacts early, avoids copying missing/optional XML, deterministic version metadata; installer reuses packager layout.

## 5. Verification performed

- Native: `docker run ... devkitpro/devkita64:latest bash -lc "source /etc/profile.d/devkit-env.sh; make clean && make -j4"`
  → `Build complete: output/SwitchSMAPI_Bootstrap.nso` (103,422 bytes), no warnings/errors. NSO magic `NSO0` validated.
- Managed: `dotnet build src/managed/SwitchSMAPI.sln -c Release` → `0 errors`; outputs include `SwitchSMAPI.dll`, `StardewModdingAPI.dll`, `SMAPI.Toolkit.CoreInterfaces.dll`, `0Harmony.dll`, `Newtonsoft.Json.dll`, `Microsoft.CSharp.dll`.
- PC mod compile test against the compat shim → `PcModTest.dll` (8,704 bytes).
- `mods/SampleMod` build → `SampleMod.dll` (11,264 bytes).
- Packaging: `python tools/package_mod.py --version 1.0.0` → `dist/SwitchSMAPI-1.0.0.zip` (1.21 MB), 17 entries inspected.
- Installer: `python tools/install.py --sd <temp dir> --zip dist/SwitchSMAPI-1.0.0.zip` → 17 files installed, both title IDs found, `SMAPI/SwitchSMAPI.dll` present.
- NPDM patcher: ran on `npdmtool`-generated NPDM (ACI0 0x320/0x90, ACID 0x80/0x2A0) → correctly located `ACID` magic at +0x200 and FAC flags in both structures.
- Python syntax check (`py_compile`) on all tools.

## 6. Remaining limitations / not verified on hardware

- No runtime execution on a real Switch was possible here. On 1.6.15.13 the
  loader is a no-op by design (see section 1).
- No valid `main.npdm` is shipped. Without one generated from the user's own
  dump, the bootstrap cannot mount `sdmc:/` and exits after logging to debug
  output; the game still boots normally.
- `subsdk9` init/relocation requires the game's runtime loader to process the
  extra NSO; Stardew 1.6.15.13 has no `rtld` module (see section 1).
- Compat shim runtime is partial: content/asset events are declared but not
  fired; `ModRegistry`/`ContentPacks` return stubs; `RegistryEmulator` is not
  Harmony-patched; many internal world/player events are not hooked because the
  1.6.15 reflection targets would need a game assembly dump to verify.
- `0Harmony.dll` copied from upstream targets a newer runtime than
  netstandard2.0; if a Mono 6.x target is ever used it must be validated/rebuilt.
- IPS patch generator still uses heuristic prologue signatures and a fixed
  bootstrap address (ASLR makes absolute patches unreliable); it is optional and
  not used by the default package.
