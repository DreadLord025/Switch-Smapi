using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using SwitchSMAPI.Framework.Logging;
using Microsoft.Xna.Framework.Graphics;

namespace SwitchSMAPI.Framework.Content {

    /// <inheritdoc cref="IContentHelper"/>
    public class ContentHelper : IContentHelper {

        private readonly string   _modDirectory;
        private readonly IMonitor _monitor;

        // Global asset editor/loader lists shared across all mods
        private static readonly List<(IAssetEditor editor, string modId)>  s_editors
            = new List<(IAssetEditor, string)>();
        private static readonly List<(IAssetLoader loader, string modId)>  s_loaders
            = new List<(IAssetLoader, string)>();

        private readonly string   _modId;

        // Per-instance views filtering to this mod's registrations
        private readonly ProxyList<IAssetEditor> _editorProxy;
        private readonly ProxyList<IAssetLoader> _loaderProxy;

        public IList<IAssetEditor> AssetEditors => _editorProxy;
        public IList<IAssetLoader> AssetLoaders => _loaderProxy;

        public ContentHelper(string modDirectory, string modId, IMonitor monitor) {
            _modDirectory = modDirectory;
            _modId        = modId;
            _monitor      = monitor;
            _editorProxy  = new ProxyList<IAssetEditor>(s_editors, modId);
            _loaderProxy  = new ProxyList<IAssetLoader>(s_loaders, modId);
        }

        public T Load<T>(string assetName, ContentSource source = ContentSource.ModFolder) {
            if (source == ContentSource.ModFolder) {
                return LoadFromModFolder<T>(assetName);
            }

            // For GameContent we delegate to the game's own content manager
            // via reflection so we don't need a hard compile-time dependency.
            return LoadFromGame<T>(assetName);
        }

        private T LoadFromModFolder<T>(string relativePath) {
            string fullPath = Path.Combine(_modDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));

            if (typeof(T) == typeof(Texture2D)) {
                throw new NotSupportedException(
                    "Loading Texture2D from mod folder is not yet supported on Switch — " +
                    "place textures in the game's content tree and use ContentSource.GameContent.");
            }

            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"Asset file not found: {fullPath}");

            if (typeof(T) == typeof(string))
                return (T)(object)File.ReadAllText(fullPath);
            if (typeof(T) == typeof(byte[]))
                return (T)(object)File.ReadAllBytes(fullPath);

            // JSON fallback
            string text = File.ReadAllText(fullPath);
            var result  = JsonConvert.DeserializeObject<T>(text);
            if (result == null)
                throw new InvalidOperationException($"Failed to deserialise asset: {fullPath}");
            return result;
        }

        private static readonly Dictionary<Type, MethodInfo> s_contentLoadMethods = new Dictionary<Type, MethodInfo>();
        private static MethodInfo? s_contentLoadDefinition;
        private static readonly object s_contentCacheLock = new object();

        private static MethodInfo? ResolveContentLoadDefinition(Type contentManagerType) {
            lock (s_contentCacheLock) {
                if (s_contentLoadDefinition != null) return s_contentLoadDefinition;
                foreach (MethodInfo method in contentManagerType.GetMethods(BindingFlags.Instance | BindingFlags.Public)) {
                    if (!method.IsGenericMethodDefinition || method.Name != "Load") continue;
                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length == 1 && parameters[0].ParameterType == typeof(string)) {
                        s_contentLoadDefinition = method;
                        break;
                    }
                }
                return s_contentLoadDefinition;
            }
        }

        private T LoadFromGame<T>(string assetName) {
            // Attempt to call Game1.content.Load<T>(assetName) via reflection.
            // This avoids a hard compile-time reference to Stardew Valley.
            try {
                var game1Type = Type.GetType("StardewValley.Game1, Stardew Valley");
                if (game1Type == null)
                    throw new InvalidOperationException("Could not resolve StardewValley.Game1");

                var contentField = game1Type.GetField("content",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (contentField == null)
                    throw new InvalidOperationException("Could not find Game1.content");

                object? contentManager = contentField.GetValue(null);
                if (contentManager == null)
                    throw new InvalidOperationException("Game1.content is null");

                MethodInfo? generic;
                lock (s_contentCacheLock) {
                    if (!s_contentLoadMethods.TryGetValue(typeof(T), out generic)) {
                        MethodInfo? definition = ResolveContentLoadDefinition(contentManager.GetType());
                        if (definition == null)
                            throw new InvalidOperationException("ContentManager.Load<T>(string) not found");
                        generic = definition.MakeGenericMethod(typeof(T));
                        s_contentLoadMethods[typeof(T)] = generic;
                    }
                }
                return (T)generic.Invoke(contentManager, new object[] { assetName })!;
            } catch (System.Reflection.TargetInvocationException ex) {
                Exception inner = ex.InnerException ?? ex;
                throw new InvalidOperationException($"Failed to load game asset '{assetName}': {inner.Message}", inner);
            } catch (Exception ex) when (ex is not InvalidOperationException || !ex.Message.StartsWith("Failed to load game asset")) {
                throw new InvalidOperationException($"Failed to load game asset '{assetName}': {ex.Message}", ex);
            }
        }

        public string NormaliseAssetName(string assetName) {
            return assetName.Replace('\\', '/').TrimStart('/');
        }

        public void InvalidateCache(string assetName) {
            _monitor.Log($"InvalidateCache: {assetName}", LogLevel.Debug);
            // Actual invalidation calls the game's content manager — NYI
        }

        public void InvalidateCache(Func<IAssetInfo, bool> predicate) {
            _monitor.Log("InvalidateCache(predicate) called", LogLevel.Debug);
        }

        // ── Global interceptors called by a Harmony patch on ContentManager.Load ──

        private static MethodInfo? s_canEditGeneric;
        private static MethodInfo? s_editGeneric;

        public static bool TryEditAsset(IAssetData data) {
            if (s_editors.Count == 0) return false;
            bool edited = false;
            Type editorInterface = typeof(IAssetEditor);
            if (s_canEditGeneric == null) {
                s_canEditGeneric = editorInterface.GetMethod(nameof(IAssetEditor.CanEdit))!;
                s_editGeneric    = editorInterface.GetMethod(nameof(IAssetEditor.Edit))!;
            }
            var canEdit = s_canEditGeneric.MakeGenericMethod(data.DataType);
            var edit    = s_editGeneric.MakeGenericMethod(data.DataType);

            // Iterate over a copy so editors can register/unregister safely.
            var snapshot = s_editors.ToArray();
            foreach (var (editor, _) in snapshot) {
                try {
                    if (canEdit.Invoke(editor, new object[] { data }) is true) {
                        edit.Invoke(editor, new object[] { data });
                        edited = true;
                    }
                } catch { /* individual editor errors must not break loading */ }
            }
            return edited;
        }

        // ── Proxy list that adds to/removes from the shared list with mod tag ──

        private sealed class ProxyList<T> : IList<T> {
            private readonly List<(T item, string modId)> _backing;
            private readonly string _modId;
            public ProxyList(List<(T, string)> backing, string modId) {
                _backing = backing; _modId = modId;
            }
            public void Add(T item)            => _backing.Add((item, _modId));
            public bool Remove(T item) {
                int idx = _backing.FindIndex(x => Equals(x.item, item) && x.modId == _modId);
                if (idx < 0) return false;
                _backing.RemoveAt(idx);
                return true;
            }
            public void Clear()                => _backing.RemoveAll(x => x.modId == _modId);
            public bool Contains(T item) {
                for (int i = 0; i < _backing.Count; ++i) {
                    if (_backing[i].modId == _modId && Equals(_backing[i].item, item))
                        return true;
                }
                return false;
            }
            public int Count {
                get {
                    int count = 0;
                    for (int i = 0; i < _backing.Count; ++i)
                        if (_backing[i].modId == _modId) ++count;
                    return count;
                }
            }
            public bool IsReadOnly             => false;
            public T    this[int i]            { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public int  IndexOf(T item)        => throw new NotSupportedException();
            public void Insert(int i, T item)  => throw new NotSupportedException();
            public void RemoveAt(int i)        => throw new NotSupportedException();
            public void CopyTo(T[] arr, int i) => throw new NotSupportedException();
            public IEnumerator<T> GetEnumerator() {
                foreach (var (item, id) in _backing)
                    if (id == _modId) yield return item;
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
                => GetEnumerator();
        }
    }
}
