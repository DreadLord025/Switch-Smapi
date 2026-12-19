using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using InternalManifest   = SwitchSMAPI.Framework.IManifest;
using InternalDependency = SwitchSMAPI.Framework.IManifestDependency;
using InternalVersion    = SwitchSMAPI.Framework.ISemanticVersion;

namespace StardewModdingAPI.Framework {

    /// <summary>Adapts the internal manifest to the upstream SMAPI 4.5.2 <see cref="IManifest"/> contract.</summary>
    internal sealed class SmapiManifestAdapter : IManifest {
        private readonly InternalManifest _inner;
        private readonly IManifestDependency[] _dependencies;
        private readonly ISemanticVersion? _minimumGameVersion;
        private readonly IManifestContentPackFor? _contentPackFor;
        private readonly string[] _updateKeys;

        public SmapiManifestAdapter(InternalManifest inner) {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));

            _dependencies = _inner.Dependencies
                .Select(d => (IManifestDependency)new DependencyAdapter(d))
                .ToArray();

            _inner.ExtraFields.TryGetValue("MinimumGameVersion", out object? minGame);
            _minimumGameVersion = TryParseVersion(minGame);

            _inner.ExtraFields.TryGetValue("ContentPackFor", out object? cp);
            _contentPackFor = BuildContentPackFor(cp);

            _inner.ExtraFields.TryGetValue("UpdateKeys", out object? uk);
            _updateKeys = BuildUpdateKeys(uk);

            var extra = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in _inner.ExtraFields)
                extra[kvp.Key] = kvp.Value!;
            ExtraFields = extra;
        }

        public string Name => _inner.Name;
        public string Author => _inner.Author;
        public string Description => _inner.Description;
        public string UniqueID => _inner.UniqueID;
        public string? EntryDll => _inner.EntryDll;
        public ISemanticVersion Version => ToCompatVersion(_inner.Version);
        public ISemanticVersion? MinimumApiVersion => ToCompatVersion(_inner.MinimumApiVersion);
        public ISemanticVersion? MinimumGameVersion => _minimumGameVersion;
        public IManifestContentPackFor? ContentPackFor => _contentPackFor;
        public IManifestDependency[] Dependencies => _dependencies;
        public string[] UpdateKeys => _updateKeys;
        public IDictionary<string, object> ExtraFields { get; }

        private static ISemanticVersion? ToCompatVersion(InternalVersion? version) {
            if (version == null) return null;
            string text = version.ToString();
            try { return new SemanticVersion(text); }
            catch (Exception) {
                return new SemanticVersion(
                    version.MajorVersion, version.MinorVersion, version.PatchVersion,
                    version.PrereleaseTag, version.BuildMetadata);
            }
        }

        private static ISemanticVersion? TryParseVersion(object? value) {
            if (value == null) return null;
            string? text = value is JToken token ? token.ToString() : value?.ToString();
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return new SemanticVersion(text!); }
            catch { return null; }
        }

        private static IManifestContentPackFor? BuildContentPackFor(object? value) {
            if (value is not JObject obj) return null;
            string? id = obj.Value<string>("UniqueID") ?? obj.Value<string>("UniqueId");
            if (string.IsNullOrWhiteSpace(id)) return null;
            return new ContentPackForAdapter(id!, TryParseVersion(obj["MinimumVersion"]));
        }

        private static string[] BuildUpdateKeys(object? value) {
            if (value is JArray arr)
                return arr.Values<string>()?.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? Array.Empty<string>();
            if (value is string[] strings)
                return strings;
            if (value is string single && !string.IsNullOrWhiteSpace(single))
                return new[] { single };
            return Array.Empty<string>();
        }

        private sealed class DependencyAdapter : IManifestDependency {
            private readonly InternalDependency _inner;
            public DependencyAdapter(InternalDependency inner) { _inner = inner; }
            public string UniqueID => _inner.UniqueID;
            public ISemanticVersion? MinimumVersion => ToCompatVersion(_inner.MinimumVersion);
            public bool IsRequired => _inner.IsRequired;
        }

        private sealed class ContentPackForAdapter : IManifestContentPackFor {
            public ContentPackForAdapter(string uniqueId, ISemanticVersion? minimumVersion) {
                UniqueID = uniqueId;
                MinimumVersion = minimumVersion;
            }
            public string UniqueID { get; }
            public ISemanticVersion? MinimumVersion { get; }
        }
    }
}
