using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SwitchSMAPI.Framework;
using SwitchSMAPI.Framework.Events;
using SwitchSMAPI.Framework.Input;
using SwitchSMAPI.Framework.Logging;

namespace SwitchSMAPI.Core {

    /// <summary>
    /// Scans the mods directory, resolves dependency order, loads each mod assembly,
    /// instantiates the <see cref="Mod"/> subclass, and calls <see cref="Mod.Entry"/>.
    /// </summary>
    public class ModLoader {

        private readonly IMonitor      _monitor;
        private readonly LogManager    _logManager;
        private readonly EventManager  _events;
        private readonly InputHelper   _input;
        private readonly ModRegistry   _registry;
        private readonly string        _globalDataRoot;

        public ModLoader(IMonitor monitor, LogManager logManager,
                         EventManager events, InputHelper input,
                         ModRegistry registry, string globalDataRoot) {
            _monitor        = monitor;
            _logManager     = logManager;
            _events         = events;
            _input          = input;
            _registry       = registry;
            _globalDataRoot = globalDataRoot;
        }

        // ── Public entry point ────────────────────────────────────────────────

        // Path to the compat StardewModdingAPI.dll that lives next to SwitchSMAPI.dll
        private static string?    s_compatAssemblyPath;
        private static string?    s_compatDirectory;
        private static Assembly?  s_compatAssembly;
        private static Assembly?  s_coreInterfacesAssembly;
        private static readonly object s_resolveLock = new();
        private static bool       s_resolverRegistered;

        /// <summary>
        /// Register the AssemblyResolve hook once so PC mods that reference
        /// "StardewModdingAPI" or "SMAPI.Toolkit.CoreInterfaces" receive our shim
        /// instead of failing to load. Call this before <see cref="LoadMods"/>.
        /// </summary>
        public static void RegisterAssemblyResolver(string compatAssemblyPath) {
            lock (s_resolveLock) {
                s_compatAssemblyPath = compatAssemblyPath;
                s_compatDirectory = Path.GetDirectoryName(compatAssemblyPath);
                if (s_resolverRegistered) return;
                s_resolverRegistered = true;
            }
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        }

        private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args) {
            AssemblyName name;
            try { name = new AssemblyName(args.Name); }
            catch { return null; }

            lock (s_resolveLock) {
                if (string.Equals(name.Name, "StardewModdingAPI", StringComparison.OrdinalIgnoreCase)) {
                    if (s_compatAssembly != null) return s_compatAssembly;
                    s_compatAssembly = TryLoadAssembly(s_compatAssemblyPath, "StardewModdingAPI.dll");
                    return s_compatAssembly;
                }

                if (string.Equals(name.Name, "SMAPI.Toolkit.CoreInterfaces", StringComparison.OrdinalIgnoreCase)) {
                    if (s_coreInterfacesAssembly != null) return s_coreInterfacesAssembly;
                    s_coreInterfacesAssembly = TryLoadAssembly(
                        s_compatDirectory != null ? Path.Combine(s_compatDirectory, "SMAPI.Toolkit.CoreInterfaces.dll") : null,
                        "SMAPI.Toolkit.CoreInterfaces.dll");
                    return s_coreInterfacesAssembly;
                }

                // Probe the requesting assembly's directory for mod-bundled dependencies.
                string? requestingPath = null;
                try { requestingPath = args.RequestingAssembly?.Location; } catch { }
                if (string.IsNullOrEmpty(requestingPath)) {
                    try { requestingPath = args.RequestingAssembly?.CodeBase; } catch { }
                }
                if (!string.IsNullOrEmpty(requestingPath) && !string.IsNullOrEmpty(name.Name)) {
                    string? dir = Path.GetDirectoryName(requestingPath);
                    if (!string.IsNullOrEmpty(dir)) {
                        Assembly? local = TryLoadAssembly(Path.Combine(dir, name.Name + ".dll"), null);
                        if (local != null) return local;
                    }
                }
            }

            return null;
        }

        private static Assembly? TryLoadAssembly(string? explicitPath, string? fallbackName) {
            try {
                if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath))
                    return Assembly.LoadFrom(explicitPath);

                string dir = Path.GetDirectoryName(typeof(ModLoader).Assembly.Location) ?? string.Empty;
                if (!string.IsNullOrEmpty(fallbackName) && dir.Length > 0) {
                    string fallback = Path.Combine(dir, fallbackName);
                    if (File.Exists(fallback))
                        return Assembly.LoadFrom(fallback);
                }
            } catch { /* resolver failures fall through to the runtime */ }
            return null;
        }

        /// <summary>Load all mods from <paramref name="modsRoot"/>.</summary>
        public void LoadMods(string modsRoot) {
            if (!Directory.Exists(modsRoot)) {
                _monitor.Log($"Mods folder not found: {modsRoot}", LogLevel.Warn);
                _monitor.Log("Create the folder and add mod subfolders to use mods.", LogLevel.Info);
                return;
            }

            // 1. Discover manifests
            var candidates = DiscoverMods(modsRoot);
            _monitor.Log($"Found {candidates.Count} mod candidate(s) in {modsRoot}", LogLevel.Debug);

            // 2. Resolve dependency order
            var ordered = ResolveDependencyOrder(candidates);

            // 3. Load each mod in order (one bad mod must never abort the others)
            foreach (var candidate in ordered) {
                try {
                    LoadOneMod(candidate);
                } catch (Exception ex) {
                    _monitor.Log($"Unexpected error loading mod '{candidate.Manifest.Name}': {ex}", LogLevel.Error);
                }
            }

            // 4. Print summary
            _registry.LogSummary();

            // 5. Raise GameLaunched now that all mods are loaded
            _events.RaiseGameLaunched();
        }

        // ── Mod discovery ─────────────────────────────────────────────────────

        private List<ModCandidate> DiscoverMods(string modsRoot) {
            var result = new List<ModCandidate>();

            string[] dirs;
            try {
                dirs = Directory.GetDirectories(modsRoot);
            } catch (Exception ex) {
                _monitor.Log($"Could not read mods folder '{modsRoot}': {ex.Message}", LogLevel.Error);
                return result;
            }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);

            foreach (string dir in dirs) {
                string manifestPath = Path.Combine(dir, "manifest.json");
                if (!File.Exists(manifestPath)) {
                    _monitor.Log($"Skipping folder with no manifest.json: {dir}", LogLevel.Warn);
                    continue;
                }

                try {
                    var manifest = ModManifest.Load(manifestPath);

                    // Validate required fields
                    if (string.IsNullOrWhiteSpace(manifest.UniqueID)) {
                        _monitor.Log($"Mod at {dir} has an empty UniqueID — skipping", LogLevel.Error);
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(manifest.EntryDll)) {
                        _monitor.Log($"Mod '{manifest.Name}' has no EntryDll — skipping", LogLevel.Error);
                        continue;
                    }

                    // Check minimum API version
                    if (manifest.MinimumApiVersion != null) {
                        var asmVersion = typeof(ModLoader).Assembly.GetName().Version ?? new Version(1, 0, 0);
                        var smapiVersion = SemanticVersion.Parse($"{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build}");
                        if (smapiVersion.IsOlderThan(manifest.MinimumApiVersion)) {
                            _monitor.Log(
                                $"Mod '{manifest.Name}' requires Switch-SMAPI {manifest.MinimumApiVersion} " +
                                $"but this is {smapiVersion} — skipping", LogLevel.Error);
                            continue;
                        }
                    }

                    // Resolve relative EntryDll paths safely inside the mod folder.
                    string dllPath = Path.GetFullPath(Path.Combine(dir, manifest.EntryDll));
                    string modDirFull = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
                    if (!dllPath.StartsWith(modDirFull, StringComparison.OrdinalIgnoreCase)) {
                        _monitor.Log($"Mod '{manifest.Name}': EntryDll escapes the mod folder — skipping", LogLevel.Error);
                        continue;
                    }
                    if (!File.Exists(dllPath)) {
                        _monitor.Log($"Mod '{manifest.Name}': EntryDll '{manifest.EntryDll}' not found at {dllPath} — skipping", LogLevel.Error);
                        continue;
                    }

                    result.Add(new ModCandidate(dir, dllPath, manifest));
                } catch (Exception ex) {
                    _monitor.Log($"Failed to parse manifest.json at {manifestPath}: {ex.Message}", LogLevel.Error);
                }
            }

            return result;
        }

        // ── Dependency resolution (topological sort) ──────────────────────────

        private List<ModCandidate> ResolveDependencyOrder(List<ModCandidate> candidates) {
            // De-duplicate UniqueIDs first (ToDictionary would throw on duplicates
            // and abort the whole mod load).
            var byId = new Dictionary<string, ModCandidate>(StringComparer.OrdinalIgnoreCase);
            var unique = new List<ModCandidate>(candidates.Count);
            foreach (var candidate in candidates) {
                string id = candidate.Manifest.UniqueID;
                if (byId.ContainsKey(id)) {
                    _monitor.Log(
                        $"Duplicate mod UniqueID '{id}' (folder '{candidate.Directory}') — skipping duplicate",
                        LogLevel.Error);
                    candidate.Skip = true;
                    continue;
                }
                byId[id] = candidate;
                unique.Add(candidate);
            }

            var order    = new List<ModCandidate>(unique.Count);
            var state    = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0=unvisited 1=visiting 2=done

            bool Visit(ModCandidate candidate) {
                string id = candidate.Manifest.UniqueID;
                if (state.TryGetValue(id, out int current)) {
                    if (current == 2) return !candidate.Skip;
                    // Cycle detected: skip the whole chain as each frame unwinds.
                    _monitor.Log($"Circular dependency detected for mod '{candidate.Manifest.Name}' — skipping", LogLevel.Error);
                    candidate.Skip = true;
                    return false;
                }

                state[id] = 1;

                foreach (var dep in candidate.Manifest.Dependencies) {
                    if (dep == null || string.IsNullOrWhiteSpace(dep.UniqueID))
                        continue;

                    if (!byId.TryGetValue(dep.UniqueID, out var depCandidate)) {
                        if (dep.IsRequired) {
                            _monitor.Log(
                                $"Mod '{candidate.Manifest.Name}' requires '{dep.UniqueID}' " +
                                $"which is not installed — skipping", LogLevel.Error);
                            candidate.Skip = true;
                        } else {
                            _monitor.Log(
                                $"Optional dependency '{dep.UniqueID}' for '{candidate.Manifest.Name}' is not installed",
                                LogLevel.Debug);
                        }
                        continue;
                    }

                    if (dep.MinimumVersion != null &&
                        depCandidate.Manifest.Version.IsOlderThan(dep.MinimumVersion)) {
                        if (dep.IsRequired) {
                            _monitor.Log(
                                $"Mod '{candidate.Manifest.Name}' requires '{dep.UniqueID}' {dep.MinimumVersion} " +
                                $"but found {depCandidate.Manifest.Version} — skipping", LogLevel.Error);
                            candidate.Skip = true;
                        } else {
                            _monitor.Log(
                                $"Optional dependency '{dep.UniqueID}' for '{candidate.Manifest.Name}' is too old " +
                                $"({depCandidate.Manifest.Version} < {dep.MinimumVersion})", LogLevel.Debug);
                        }
                        continue;
                    }

                    bool dependencyOk = Visit(depCandidate);
                    if (!dependencyOk && dep.IsRequired) {
                        _monitor.Log(
                            $"Mod '{candidate.Manifest.Name}' requires '{dep.UniqueID}' which failed to load — skipping",
                            LogLevel.Error);
                        candidate.Skip = true;
                    }
                }

                state[id] = 2;
                if (!candidate.Skip) {
                    order.Add(candidate);
                    return true;
                }
                return false;
            }

            foreach (var c in unique) {
                if (!state.ContainsKey(c.Manifest.UniqueID))
                    Visit(c);
            }
            return order;
        }

        // ── Load one mod ──────────────────────────────────────────────────────

        private void LoadOneMod(ModCandidate candidate) {
            string name = candidate.Manifest.Name;
            _monitor.Log($"Loading mod: {name} {candidate.Manifest.Version}", LogLevel.Debug);

            Assembly asm;
            try {
                asm = Assembly.LoadFrom(candidate.DllPath);
            } catch (Exception ex) {
                _monitor.Log($"  Failed to load assembly for '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            // ── Check for PC mods that subclass StardewModdingAPI.Mod (compat path) ──
            //
            // We detect via string comparison on the base-type name so that SwitchSMAPI.dll
            // does NOT need a compile-time reference to StardewModdingAPI.dll — which would
            // create a circular dependency.  At runtime the compat assembly is already loaded
            // by the AssemblyResolve hook before we get here.
            //
            Type[] exportedTypes;
            try {
                exportedTypes = asm.GetExportedTypes();
            } catch (ReflectionTypeLoadException ex) {
                exportedTypes = ex.Types.Where(t => t != null).ToArray()!;
                _monitor.Log($"  Some types in '{name}' failed to load: {ex.Message}", LogLevel.Warn);
            } catch (Exception ex) {
                _monitor.Log($"  Failed to inspect types in '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            bool isSmapiMod = false;
            Type? smapiModType = null;
            foreach (Type t in exportedTypes) {
                if (t.IsAbstract) continue;
                Type? baseType = t.BaseType;
                while (baseType != null) {
                    if (baseType.FullName == "StardewModdingAPI.Mod") {
                        isSmapiMod  = true;
                        smapiModType = t;
                        break;
                    }
                    baseType = baseType.BaseType;
                }
                if (isSmapiMod) break;
            }

            if (isSmapiMod && smapiModType != null) {
                LoadSmapiMod(candidate, smapiModType);
                return;
            }

            // ── Native SwitchSMAPI mod path ────────────────────────────────────

            Type? modType = null;
            foreach (Type t in exportedTypes) {
                if (!t.IsAbstract && typeof(Mod).IsAssignableFrom(t)) {
                    modType = t;
                    break;
                }
            }

            if (modType == null) {
                _monitor.Log($"  No Mod subclass found in '{name}' — skipping", LogLevel.Error);
                return;
            }

            Mod modInstance;
            try {
                modInstance = (Mod)Activator.CreateInstance(modType)!;
            } catch (Exception ex) {
                _monitor.Log($"  Failed to instantiate {modType.FullName} for '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            // Build the helper
            var helper = new ModHelper(
                modDirectory: candidate.Directory,
                manifest:     candidate.Manifest,
                events:       _events,
                inputHelper:  _input,
                logManager:   _logManager,
                globalDataRoot: _globalDataRoot);

            // Wire monitor and helper onto the Mod base
            modInstance.ModManifest = candidate.Manifest;
            modInstance.Monitor     = _logManager.GetMonitor(name);
            modInstance.Helper      = helper;

            // Register before calling Entry so mods can look themselves up.
            var entry = new ModEntry(candidate.Manifest, modInstance, helper);
            if (!_registry.Register(entry)) {
                _monitor.Log($"  Mod '{name}' has a duplicate UniqueID — skipping", LogLevel.Error);
                return;
            }

            // Call Entry
            try {
                modInstance.Entry(helper);
                _monitor.Log($"  Loaded: {name}", LogLevel.Info);
            } catch (Exception ex) {
                _monitor.Log($"  Mod '{name}' threw an exception in Entry(): {ex}", LogLevel.Error);
                entry.HasErrors = true;
            }
        }

        // ── PC mod loader (via StardewModdingAPI compat shim) ─────────────────
        //
        // The mod subclasses StardewModdingAPI.Mod.  We create a SmapiModHelper
        // (from the compat assembly) and wire it using the same reflection trick.

        private void LoadSmapiMod(ModCandidate candidate, Type modType) {
            string name = candidate.Manifest.Name;
            _monitor.Log($"  Detected as PC mod (StardewModdingAPI.Mod) — using compat shim", LogLevel.Debug);

            // Instantiate the PC mod
            object modInstance;
            try {
                modInstance = Activator.CreateInstance(modType)!;
            } catch (Exception ex) {
                _monitor.Log($"  Failed to instantiate {modType.FullName} for '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            // Build the compat IModHelper via StardewModdingAPI.Framework.SmapiModHelper
            // We do everything via reflection so SwitchSMAPI.dll doesn't reference the compat dll.
            Assembly? compatAsm = s_compatAssembly;
            if (compatAsm == null) {
                _monitor.Log($"  Compat assembly (StardewModdingAPI.dll) not loaded — cannot load PC mod '{name}'", LogLevel.Error);
                return;
            }

            Type? helperType = compatAsm.GetType("StardewModdingAPI.Framework.SmapiModHelper");
            if (helperType == null) {
                _monitor.Log($"  SmapiModHelper type not found in compat assembly — skipping '{name}'", LogLevel.Error);
                return;
            }

            // Build the manifest adapter: SmapiModHelper expects StardewModdingAPI.IManifest.
            // We pass the same IManifest instance from our internal manifest load;
            // SmapiModHelper only uses it for Name/UniqueID/Version which are interface-compatible.
            object? smapiHelper;
            try {
                smapiHelper = Activator.CreateInstance(helperType,
                    candidate.Directory,    // string modDirectory
                    candidate.Manifest,     // IManifest  (duck-typed — same shape)
                    _events,               // InternalEventManager
                    _input,                // InternalInputHelper
                    _logManager,           // InternalLogManager
                    _globalDataRoot        // string globalDataRoot
                );
            } catch (Exception ex) {
                _monitor.Log($"  Failed to create SmapiModHelper for '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            // Wire properties on the mod instance using reflection
            try {
                // Walk up to find the StardewModdingAPI.Mod base class (where the property setters live)
                Type? baseType = modType;
                while (baseType != null && baseType.FullName != "StardewModdingAPI.Mod")
                    baseType = baseType.BaseType;

                if (baseType == null) {
                    _monitor.Log($"  Could not find StardewModdingAPI.Mod in hierarchy for '{name}'", LogLevel.Error);
                    return;
                }

                // Create a compat-typed manifest adapter so the Mod.ModManifest property gets the right type
                object? adaptedManifest = candidate.Manifest;
                Type? manifestAdapterType = compatAsm.GetType("StardewModdingAPI.Framework.SmapiManifestAdapter");
                if (manifestAdapterType != null)
                    adaptedManifest = Activator.CreateInstance(manifestAdapterType, candidate.Manifest);

                // Create a compat-typed monitor wrapper
                object? smapiMonitor = null;
                Type? monitorType = compatAsm.GetType("StardewModdingAPI.Framework.SmapiMonitor");
                if (monitorType != null) {
                    var innerMonitor = _logManager.GetMonitor(name);
                    smapiMonitor = Activator.CreateInstance(monitorType, innerMonitor);
                }

                var propFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                baseType.GetProperty("ModManifest", propFlags)?.SetValue(modInstance, adaptedManifest);
                if (smapiMonitor != null)
                    baseType.GetProperty("Monitor", propFlags)?.SetValue(modInstance, smapiMonitor);
                baseType.GetProperty("Helper", propFlags)?.SetValue(modInstance, smapiHelper);

            } catch (Exception ex) {
                _monitor.Log($"  Failed to wire mod properties for '{name}': {ex.Message}", LogLevel.Error);
                return;
            }

            // Register before calling Entry so mods can look themselves up
            var entry = new SmapiModEntry(candidate.Manifest, modInstance, name);
            if (!_registry.RegisterSmapiMod(entry)) {
                _monitor.Log($"  Mod '{name}' has a duplicate UniqueID — skipping", LogLevel.Error);
                return;
            }

            // Call Entry(helper) — mod declares Entry(IModHelper) on the actual type
            try {
                var entryMethod = modType.GetMethod("Entry", BindingFlags.Instance | BindingFlags.Public);
                if (entryMethod == null) {
                    _monitor.Log($"  PC mod '{name}' has no public Entry(IModHelper) method", LogLevel.Error);
                    entry.HasErrors = true;
                    return;
                }
                entryMethod.Invoke(modInstance, new[] { smapiHelper });
                _monitor.Log($"  Loaded (PC mod): {name}", LogLevel.Info);
            } catch (TargetInvocationException ex) {
                Exception inner = ex.InnerException ?? ex;
                _monitor.Log($"  PC mod '{name}' threw an exception in Entry(): {inner}", LogLevel.Error);
                entry.HasErrors = true;
            } catch (Exception ex) {
                _monitor.Log($"  PC mod '{name}' threw an exception in Entry(): {ex}", LogLevel.Error);
                entry.HasErrors = true;
            }
        }

        // ── Inner types ────────────────────────────────────────────────────────

        private sealed class ModCandidate {
            public string       Directory { get; }
            public string       DllPath   { get; }
            public IManifest    Manifest  { get; }
            public bool         Skip      { get; set; }

            public ModCandidate(string directory, string dllPath, IManifest manifest) {
                Directory = directory;
                DllPath   = dllPath;
                Manifest  = manifest;
            }
        }
    }
}
