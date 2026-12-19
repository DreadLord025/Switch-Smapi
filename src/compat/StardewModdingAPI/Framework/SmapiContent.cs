using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using xTile;
using InternalContentHelper = SwitchSMAPI.Framework.Content.ContentHelper;
using InternalMonitor       = SwitchSMAPI.Framework.Logging.Monitor;

namespace StardewModdingAPI.Framework {

    /// <summary>Concrete <see cref="IAssetName"/> implementation for the compat layer.</summary>
    internal sealed class SmapiAssetName : IAssetName {
        public string Name { get; }
        public string BaseName { get; }
        public string? LocaleCode { get; }
        public LocalizedContentManager.LanguageCode? LanguageCode { get; }

        public SmapiAssetName(string rawName) {
            Name = Normalise(rawName);
            int dot = Name.LastIndexOf('.');
            int slash = Name.LastIndexOf('/');
            if (dot > slash + 1 && dot < Name.Length - 1) {
                BaseName = Name.Substring(0, dot);
                LocaleCode = Name.Substring(dot + 1);
                if (Enum.TryParse(LocaleCode.Replace('-', '_'), ignoreCase: true, out LocalizedContentManager.LanguageCode code))
                    LanguageCode = code;
            } else {
                BaseName = Name;
            }
        }

        public bool IsEquivalentTo(string? assetName, bool useBaseName = false) {
            if (assetName == null) return false;
            string other = Normalise(assetName);
            string left = useBaseName ? BaseName : Name;
            string right = useBaseName ? new SmapiAssetName(other).BaseName : other;
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        public bool IsEquivalentTo(IAssetName? assetName, bool useBaseName = false)
            => assetName != null && IsEquivalentTo(assetName.Name, useBaseName);

        public bool StartsWith(string? prefix, bool allowPartialWord = true, bool allowSubfolder = true) {
            if (prefix == null) return false;
            string normPrefix = Normalise(prefix);
            if (!Name.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
                return false;
            if (Name.Length == normPrefix.Length)
                return true;
            if (!allowSubfolder && Name.Length > normPrefix.Length)
                return false;
            char next = Name[normPrefix.Length];
            if (!allowPartialWord && next != '/' && next != '.' && next != '_' && next != '-')
                return false;
            return true;
        }

        public bool IsDirectlyUnderPath(string? assetFolder) {
            if (assetFolder == null) return false;
            string folder = Normalise(assetFolder);
            string parent = BaseName;
            int slash = parent.LastIndexOf('/');
            string parentFolder = slash >= 0 ? parent.Substring(0, slash) : string.Empty;
            return string.Equals(parentFolder, folder, StringComparison.OrdinalIgnoreCase);
        }

        public bool Equals(IAssetName? other)
            => other != null && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is IAssetName other && Equals(other);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

        IAssetName IAssetName.GetBaseAssetName() => new SmapiAssetName(BaseName);

        public override string ToString() => Name;

        private static string Normalise(string? raw) =>
            (raw ?? string.Empty).Replace('\\', '/').Trim('/');
    }

    internal sealed class ShimAssetInfo : IAssetInfo {
        public string? Locale { get; }
        public IAssetName Name { get; }
        public IAssetName NameWithoutLocale => ((IAssetName)Name).GetBaseAssetName();
        public Type DataType { get; }

        public ShimAssetInfo(string assetName, Type dataType, string? locale = null) {
            Name = new SmapiAssetName(assetName);
            Locale = locale ?? (Name as SmapiAssetName)?.LocaleCode;
            DataType = dataType;
        }
    }

    internal sealed class ShimAssetData : IAssetData {
        private object _data;
        public string? Locale { get; }
        public IAssetName Name { get; }
        public IAssetName NameWithoutLocale => ((IAssetName)Name).GetBaseAssetName();
        public Type DataType => _data?.GetType() ?? typeof(object);
        object IAssetData<object>.Data => _data;

        public ShimAssetData(object data, string? assetName = null) {
            _data = data;
            Name = new SmapiAssetName(assetName ?? "Patch");
        }

        public void ReplaceWith(object value) => _data = value;

        public IAssetDataForDictionary<TKey, TValue> AsDictionary<TKey, TValue>() {
            if (_data is IDictionary<TKey, TValue> dict)
                return new DictionaryData<TKey, TValue>(this, dict);
            throw new InvalidOperationException($"The asset data is not an IDictionary<{typeof(TKey).Name}, {typeof(TValue).Name}>.");
        }

        public IAssetDataForImage AsImage() {
            if (_data is Texture2D texture)
                return new ImageData(this, texture, assetName);
            throw new InvalidOperationException("The asset data is not a Texture2D.");
        }

        public IAssetDataForMap AsMap() {
            if (_data is Map map)
                return new MapData(this, map);
            throw new InvalidOperationException("The asset data is not an xTile Map.");
        }

        public TData GetData<TData>() {
            if (_data is TData typed) return typed;
            throw new InvalidOperationException($"The asset data is not a {typeof(TData).FullName}.");
        }

        private string? assetName => Name?.Name;

        private sealed class DictionaryData<TKey, TValue> : IAssetDataForDictionary<TKey, TValue> {
            private readonly ShimAssetData _parent;
            public DictionaryData(ShimAssetData parent, IDictionary<TKey, TValue> data) { _parent = parent; Data = data; }
            public IDictionary<TKey, TValue> Data { get; set; }
            public string? Locale => _parent.Locale;
            public IAssetName Name => _parent.Name;
            public IAssetName NameWithoutLocale => _parent.NameWithoutLocale;
            public Type DataType => typeof(IDictionary<TKey, TValue>);
            public void ReplaceWith(IDictionary<TKey, TValue> value) { Data = value; _parent.ReplaceWith(value); }
        }

        private sealed class ImageData : IAssetDataForImage {
            private readonly ShimAssetData _parent;
            public ImageData(ShimAssetData parent, Texture2D data, string? assetName) { _parent = parent; Data = data; }
            public Texture2D Data { get; set; }
            public string? Locale => _parent.Locale;
            public IAssetName Name => _parent.Name;
            public IAssetName NameWithoutLocale => _parent.NameWithoutLocale;
            public Type DataType => typeof(Texture2D);
            public void ReplaceWith(Texture2D value) { Data = value; _parent.ReplaceWith(value); }
            public void PatchImage(Texture2D source, Rectangle? sourceArea = null, Rectangle? targetArea = null, PatchMode patchMode = PatchMode.Replace) { }
            public void PatchImage(IRawTextureData source, Rectangle? sourceArea = null, Rectangle? targetArea = null, PatchMode patchMode = PatchMode.Replace) { }
            public bool ExtendImage(int minWidth, int minHeight) => false;
        }

        private sealed class MapData : IAssetDataForMap {
            private readonly ShimAssetData _parent;
            public MapData(ShimAssetData parent, Map data) { _parent = parent; Data = data; }
            public Map Data { get; set; }
            public string? Locale => _parent.Locale;
            public IAssetName Name => _parent.Name;
            public IAssetName NameWithoutLocale => _parent.NameWithoutLocale;
            public Type DataType => typeof(Map);
            public void ReplaceWith(Map value) { Data = value; _parent.ReplaceWith(value); }
            public void PatchMap(Map source, Rectangle? sourceArea = null, Rectangle? targetArea = null, PatchMapMode patchMode = PatchMapMode.Overlay) { }
            public bool ExtendMap(int minWidth = 0, int minHeight = 0) => false;
        }
    }

    /// <summary>Bridges upstream <see cref="IGameContentHelper"/> to the internal content helper.</summary>
    internal sealed class SmapiGameContentHelper : IGameContentHelper {
        private readonly InternalContentHelper _inner;
        private readonly InternalMonitor _monitor;

        public string ModID { get; }
        public string CurrentLocale => GetLocaleName();
        public LocalizedContentManager.LanguageCode CurrentLocaleConstant =>
            Enum.TryParse(CurrentLocale.Replace('-', '_'), true, out LocalizedContentManager.LanguageCode code)
                ? code
                : LocalizedContentManager.LanguageCode.en;

        public SmapiGameContentHelper(InternalContentHelper inner, InternalMonitor monitor, string modId) {
            _inner = inner;
            _monitor = monitor;
            ModID = modId;
        }

        public IAssetName ParseAssetName(string rawName) => new SmapiAssetName(rawName);

        public bool DoesAssetExist<T>(IAssetName assetName) where T : notnull {
            try { Load<T>(assetName); return true; }
            catch { return false; }
        }

        public T Load<T>(string assetName) where T : notnull
            => _inner.Load<T>(assetName, SwitchSMAPI.Framework.Content.ContentSource.GameContent);

        public T Load<T>(IAssetName assetName) where T : notnull
            => Load<T>(assetName?.Name ?? string.Empty);

        public bool InvalidateCache(string assetName) {
            _inner.InvalidateCache(assetName);
            return true;
        }

        public bool InvalidateCache(IAssetName assetName)
            => InvalidateCache(assetName?.Name ?? string.Empty);

        public bool InvalidateCache<T>() where T : notnull
            => InvalidateCache(info => info.DataType == typeof(T));

        public bool InvalidateCache(Func<IAssetInfo, bool> predicate) {
            _inner.InvalidateCache(info => predicate(new ShimAssetInfo(info.AssetName, info.DataType)));
            return true;
        }

        public IAssetData GetPatchHelper<T>(T data, string? assetName = null) where T : notnull
            => new ShimAssetData(data!, assetName ?? "Patch");

        private static string GetLocaleName() {
            try {
                return LocalizedContentManager.CurrentLanguageCode.ToString();
            } catch {
                return "en";
            }
        }
    }

    /// <summary>Bridges upstream <see cref="IModContentHelper"/> to the internal content helper.</summary>
    internal sealed class SmapiModContentHelper : IModContentHelper {
        private readonly InternalContentHelper _inner;
        public string ModID { get; }

        public SmapiModContentHelper(InternalContentHelper inner, string modId) {
            _inner = inner;
            ModID = modId;
        }

        public bool DoesAssetExist<T>(string relativePath) where T : notnull {
            try { Load<T>(relativePath); return true; }
            catch { return false; }
        }

        public T Load<T>(string relativePath) where T : notnull
            => _inner.Load<T>(relativePath, SwitchSMAPI.Framework.Content.ContentSource.ModFolder);

        public IAssetName GetInternalAssetName(string relativePath) => new SmapiAssetName(relativePath);

        public IAssetData GetPatchHelper<T>(T data, string? relativePath = null) where T : notnull
            => new ShimAssetData(data!, relativePath ?? "Patch");
    }
}
