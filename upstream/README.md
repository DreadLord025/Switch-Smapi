# Vendored upstream: Pathoschild/SMAPI

This directory contains a pristine source snapshot of the official
[SMAPI](https://github.com/Pathoschild/SMAPI) repository used as the API
contract for the Switch-SMAPI compatibility layer.

- Upstream tag: `4.5.2` (release of 2026-03-22)
- Upstream commit: `git rev-parse 4.5.2^{commit}` (see `.upstream-commit` below)
- License: MIT / LGPL-3.0 (see `SMAPI/LICENSE.txt` and individual file headers)

## What is integrated from upstream

- `src/SMAPI.Toolkit.CoreInterfaces/*.cs` is compiled verbatim into
  `SMAPI.Toolkit.CoreInterfaces.dll` so that mods built against SMAPI 4.x bind
  to the correct interface identities (`StardewModdingAPI.IManifest`,
  `IManifestDependency`, `IManifestContentPackFor`, `ISemanticVersion`).
- The public API surface of `src/SMAPI/` (interfaces, `Mod`, `SButton`,
  `SemanticVersion`, `Translation`, `Events/*`, `Enums/*`, `Utilities/*`) is
  compiled verbatim or with minimal shims into the compat
  `StardewModdingAPI.dll`.
- Upstream `SMAPI.Toolkit/SemanticVersion.cs`,
  `SemanticVersionComparer.cs`, `Framework/SemanticVersionReader.cs` and
  `Utilities/Platform.cs` are compiled into `StardewModdingAPI.dll` as the
  version implementation used by the shim.

The full upstream engine (SCore, game rewriting, content pipeline, etc.) is
**not** executed on Switch; see `docs/AUDIT.md` for the technical reasons
(Stardew Valley on Switch is compiled to native C++ by Sickhead's BRUTE and has
no Mono runtime or managed assemblies).
