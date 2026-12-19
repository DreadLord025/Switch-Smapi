using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using StardewModdingAPI.Utilities;
using StardewValley;
using InternalDataHelper     = SwitchSMAPI.Framework.Data.DataHelper;
using InternalReflector     = SwitchSMAPI.Framework.Reflection.Reflector;
using InternalTranslation   = SwitchSMAPI.Framework.Translation.TranslationHelper;
using InternalTrans         = SwitchSMAPI.Framework.Translation.Translation;
using InternalMultiplayer   = SwitchSMAPI.Framework.Multiplayer.MultiplayerHelper;
using InternalPeer          = SwitchSMAPI.Framework.Events.IMultiplayerPeer;
using InternalMonitor       = SwitchSMAPI.Framework.Logging.Monitor;

namespace StardewModdingAPI.Framework {

    internal sealed class SmapiDataHelper : IDataHelper {
        private readonly InternalDataHelper _inner;
        public SmapiDataHelper(InternalDataHelper inner) => _inner = inner;

        public TModel? ReadJsonFile<TModel>(string path) where TModel : class
            => _inner.ReadJsonFile<TModel>(path);

        public void WriteJsonFile<TModel>(string path, TModel? data) where TModel : class {
            if (data != null) _inner.WriteJsonFile(path, data);
        }

        public TModel? ReadGlobalData<TModel>(string key) where TModel : class
            => _inner.ReadGlobalData<TModel>(key);

        public void WriteGlobalData<TModel>(string key, TModel? data) where TModel : class {
            if (data != null) _inner.WriteGlobalData(key, data);
        }

        public TModel? ReadSaveData<TModel>(string key) where TModel : class
            => _inner.ReadSaveData<TModel>(key);

        public void WriteSaveData<TModel>(string key, TModel? data) where TModel : class {
            if (data != null) _inner.WriteSaveData(key, data);
        }
    }

    internal sealed class SmapiReflectionHelper : IReflectionHelper {
        private readonly InternalReflector _inner;
        public string ModID { get; }

        public SmapiReflectionHelper(InternalReflector inner, string modId) {
            _inner = inner;
            ModID = modId;
        }

        public IReflectedField<TValue> GetField<TValue>(object obj, string name, bool required = true)
            => new FieldWrapper<TValue>(_inner.GetField<TValue>(obj, name, required));

        public IReflectedField<TValue> GetField<TValue>(Type type, string name, bool required = true)
            => new FieldWrapper<TValue>(_inner.GetField<TValue>(type, name, required));

        public IReflectedProperty<TValue> GetProperty<TValue>(object obj, string name, bool required = true)
            => new PropertyWrapper<TValue>(_inner.GetProperty<TValue>(obj, name, required));

        public IReflectedProperty<TValue> GetProperty<TValue>(Type type, string name, bool required = true)
            => new PropertyWrapper<TValue>(_inner.GetProperty<TValue>(type, name, required));

        public IReflectedMethod GetMethod(object obj, string name, bool required = true)
            => new MethodWrapper(_inner.GetMethod(obj, name, required));

        public IReflectedMethod GetMethod(Type type, string name, bool required = true)
            => new MethodWrapper(_inner.GetMethod(type, name, required));

        private sealed class FieldWrapper<TValue> : IReflectedField<TValue> {
            private readonly SwitchSMAPI.Framework.Reflection.IPrivateField<TValue> _inner;
            public FieldWrapper(SwitchSMAPI.Framework.Reflection.IPrivateField<TValue> inner) => _inner = inner;
            public FieldInfo FieldInfo => _inner.FieldInfo;
            public TValue GetValue() => _inner.GetValue();
            public void SetValue(TValue value) => _inner.SetValue(value);
        }

        private sealed class PropertyWrapper<TValue> : IReflectedProperty<TValue> {
            private readonly SwitchSMAPI.Framework.Reflection.IPrivateProperty<TValue> _inner;
            public PropertyWrapper(SwitchSMAPI.Framework.Reflection.IPrivateProperty<TValue> inner) => _inner = inner;
            public PropertyInfo PropertyInfo => _inner.PropertyInfo;
            public TValue GetValue() => _inner.GetValue();
            public void SetValue(TValue value) => _inner.SetValue(value);
        }

        private sealed class MethodWrapper : IReflectedMethod {
            private readonly SwitchSMAPI.Framework.Reflection.IPrivateMethod _inner;
            public MethodWrapper(SwitchSMAPI.Framework.Reflection.IPrivateMethod inner) => _inner = inner;
            public MethodInfo MethodInfo => _inner.MethodInfo;
            public TValue Invoke<TValue>(params object?[] arguments) => _inner.Invoke<TValue>(arguments);
            public void Invoke(params object?[] arguments) => _inner.Invoke(arguments);
        }
    }

    internal sealed class SmapiTranslationHelper : ITranslationHelper {
        private readonly InternalTranslation _inner;
        public string ModID { get; }
        public string Locale => _inner.Locale;
        public LocalizedContentManager.LanguageCode LocaleEnum =>
            Enum.TryParse(_inner.Locale.Replace('-', '_'), true, out LocalizedContentManager.LanguageCode code)
                ? code
                : LocalizedContentManager.LanguageCode.en;

        public SmapiTranslationHelper(InternalTranslation inner, string modId) {
            _inner = inner;
            ModID = modId;
        }

        public bool ContainsKey(string key)
            => _inner.GetTranslations().Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

        public IEnumerable<string> GetKeys() => _inner.GetTranslations();

        public IEnumerable<Translation> GetTranslations()
            => _inner.GetTranslations().Select(key => Get(key));

        public Translation Get(string key) {
            InternalTrans value = _inner.Get(key);
            return new Translation(_inner.Locale, key, value.ToString());
        }

        public Translation Get(string key, object? tokens) {
            InternalTrans value = _inner.Get(key, tokens);
            return new Translation(_inner.Locale, key, value.ToString());
        }

        public IDictionary<string, Translation> GetInAllLocales(string key, bool withFallback = false)
            => new Dictionary<string, Translation> { [_inner.Locale] = Get(key) };
    }

    internal sealed class SmapiMultiplayerHelper : IMultiplayerHelper {
        private readonly InternalMultiplayer _inner;
        private static long s_nextId;
        public string ModID { get; }

        public SmapiMultiplayerHelper(InternalMultiplayer inner, string modId) {
            _inner = inner;
            ModID = modId;
        }

        public long GetNewID() => System.Threading.Interlocked.Increment(ref s_nextId);

        public IEnumerable<GameLocation> GetActiveLocations() => Enumerable.Empty<GameLocation>();

        public IMultiplayerPeer? GetConnectedPlayer(long id) {
            InternalPeer? peer = _inner.GetConnectedPlayer(id);
            return peer != null ? new PeerAdapter(peer) : null;
        }

        public IEnumerable<IMultiplayerPeer> GetConnectedPlayers()
            => _inner.GetConnectedPlayers().Select(p => (IMultiplayerPeer)new PeerAdapter(p));

        public void SendMessage<TMessage>(TMessage message, string messageType, string[]? modIDs = null, long[]? playerIDs = null)
            => _inner.SendMessage(message, messageType, modIDs, playerIDs);

        internal static ISemanticVersion? ParseVersion(string? text) {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return new SemanticVersion(text!); }
            catch { return null; }
        }

        private sealed class PeerAdapter : IMultiplayerPeer {
            private readonly InternalPeer _inner;
            public PeerAdapter(InternalPeer inner) => _inner = inner;
            public long PlayerID => _inner.PlayerID;
            public bool IsHost => _inner.IsHost;
            public bool IsSplitScreen => false;
            public bool HasSmapi => _inner.HasSmapi;
            public int? ScreenID => null;
            public GamePlatform? Platform => GamePlatform.Switch;
            public ISemanticVersion? GameVersion => ParseVersion(_inner.GameVersion);
            public ISemanticVersion? ApiVersion => ParseVersion(_inner.SmapiVersion);
            public IEnumerable<IMultiplayerPeerMod> Mods => Enumerable.Empty<IMultiplayerPeerMod>();
            public IMultiplayerPeerMod? GetMod(string? id) => null;
        }
    }

    internal sealed class SmapiCommandHelper : ICommandHelper {
        private readonly Dictionary<string, (string doc, Action<string, string[]> cb)> _commands
            = new(StringComparer.OrdinalIgnoreCase);
        public string ModID { get; }

        public SmapiCommandHelper(string modId = "") => ModID = modId;

        public ICommandHelper Add(string name, string documentation, Action<string, string[]> callback) {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Command name must not be blank.", nameof(name));
            _commands[name.Trim()] = (documentation ?? string.Empty,
                callback ?? throw new ArgumentNullException(nameof(callback)));
            return this;
        }

        public bool Trigger(string name, string[] arguments) {
            if (_commands.TryGetValue(name?.Trim() ?? string.Empty, out var cmd)) {
                try { cmd.cb(name!, arguments ?? Array.Empty<string>()); }
                catch { /* mod errors must not crash */ }
                return true;
            }
            return false;
        }
    }

    internal sealed class SimpleCompatManifest : IManifest {
        public string Name { get; }
        public string Description { get; }
        public string Author { get; }
        public ISemanticVersion Version { get; }
        public ISemanticVersion? MinimumApiVersion => null;
        public ISemanticVersion? MinimumGameVersion => null;
        public string UniqueID { get; }
        public string? EntryDll => null;
        public IManifestContentPackFor? ContentPackFor => null;
        public IManifestDependency[] Dependencies { get; } = Array.Empty<IManifestDependency>();
        public string[] UpdateKeys { get; } = Array.Empty<string>();
        public IDictionary<string, object> ExtraFields { get; } = new Dictionary<string, object>();

        public SimpleCompatManifest(string id, string name, string description, string author, ISemanticVersion version) {
            UniqueID = id;
            Name = name;
            Description = description;
            Author = author;
            Version = version;
        }
    }

    internal sealed class ShimContentPack : IContentPack {
        public string DirectoryPath { get; }
        public IManifest Manifest { get; }
        public ITranslationHelper Translation { get; }
        public IModContentHelper ModContent { get; }
        private readonly InternalDataHelper _data;

        public ShimContentPack(string directoryPath, IManifest manifest, InternalTranslation translation, IModContentHelper content, InternalDataHelper data) {
            DirectoryPath = directoryPath;
            Manifest = manifest;
            Translation = new SmapiTranslationHelper(translation, manifest.UniqueID);
            ModContent = content;
            _data = data;
        }

        public bool HasFile(string path)
            => File.Exists(Path.Combine(DirectoryPath, path.Replace('/', Path.DirectorySeparatorChar)));

        public TModel? ReadJsonFile<TModel>(string path) where TModel : class {
            string full = Path.Combine(DirectoryPath, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return null;
            try { return JsonConvert.DeserializeObject<TModel>(File.ReadAllText(full)); }
            catch { return null; }
        }

        public void WriteJsonFile<TModel>(string path, TModel data) where TModel : class {
            string full = Path.Combine(DirectoryPath, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, JsonConvert.SerializeObject(data, Formatting.Indented));
        }
    }

    internal sealed class SmapiContentPackHelper : IContentPackHelper {
        private readonly string _modDirectory;
        private readonly InternalMonitor _monitor;
        private readonly string _globalDataRoot;
        public string ModID { get; }

        public SmapiContentPackHelper(string modDirectory, string modId, InternalMonitor monitor, string globalDataRoot) {
            _modDirectory = modDirectory;
            ModID = modId;
            _monitor = monitor;
            _globalDataRoot = globalDataRoot;
        }

        public IEnumerable<IContentPack> GetOwned() => Enumerable.Empty<IContentPack>();

        public IContentPack CreateFake(string directoryPath)
            => CreatePack(directoryPath, ModID + ".Fake", "Fake Content Pack", "", "Unknown", new SemanticVersion(1, 0, 0));

        public IContentPack CreateTemporary(string directoryPath, string id, string name, string description, string author, ISemanticVersion version)
            => CreatePack(directoryPath, id, name, description, author, version);

        private IContentPack CreatePack(string dir, string id, string name, string description, string author, ISemanticVersion version) {
            var manifest = new SimpleCompatManifest(id, name, description, author, version);
            var monitor = _monitor;
            var translation = new InternalTranslation(dir, monitor);
            var content = new SmapiModContentHelper(
                new SwitchSMAPI.Framework.Content.ContentHelper(dir, id, monitor), id);
            var data = new InternalDataHelper(dir, id, _globalDataRoot, monitor);
            return new ShimContentPack(dir, manifest, translation, content, data);
        }
    }

    internal sealed class SmapiModRegistry : IModRegistry {
        public string ModID { get; }
        public SmapiModRegistry(string modId) => ModID = modId;

        public IEnumerable<IModInfo> GetAll() => Enumerable.Empty<IModInfo>();
        public IModInfo? Get(string uniqueID) => null;
        public IModInfo? GetFromNamespacedId(string? namespacedId, bool requirePrefix = false) => null;
        public bool IsLoaded(string uniqueID) => false;
        public object? GetApi(string uniqueID) => null;
        public TInterface? GetApi<TInterface>(string uniqueID) where TInterface : class => null;
    }
}
