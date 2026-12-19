using System.IO;
using Newtonsoft.Json;
using StardewModdingAPI.Events;
using InternalEventManager  = SwitchSMAPI.Framework.Events.EventManager;
using InternalInputHelper   = SwitchSMAPI.Framework.Input.InputHelper;
using InternalLogManager    = SwitchSMAPI.Framework.Logging.LogManager;
using InternalMonitor       = SwitchSMAPI.Framework.Logging.Monitor;
using InternalContentHelper = SwitchSMAPI.Framework.Content.ContentHelper;
using InternalDataHelper    = SwitchSMAPI.Framework.Data.DataHelper;
using InternalReflector     = SwitchSMAPI.Framework.Reflection.Reflector;
using InternalTranslation   = SwitchSMAPI.Framework.Translation.TranslationHelper;
using InternalMultiplayer   = SwitchSMAPI.Framework.Multiplayer.MultiplayerHelper;

namespace StardewModdingAPI.Framework {

    /// <summary>Implements upstream <see cref="IModHelper"/> for PC mods running on Switch.</summary>
    internal sealed class SmapiModHelper : IModHelper {
        private static readonly JsonSerializerSettings ConfigJson = new() {
            Formatting           = Formatting.Indented,
            NullValueHandling    = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Include,
        };

        public string DirectoryPath { get; }
        public IModEvents Events { get; }
        public ICommandHelper ConsoleCommands { get; }
        public IGameContentHelper GameContent { get; }
        public IModContentHelper ModContent { get; }
        public IContentPackHelper ContentPacks { get; }
        public IDataHelper Data { get; }
        public IInputHelper Input { get; }
        public IReflectionHelper Reflection { get; }
        public IModRegistry ModRegistry { get; }
        public IMultiplayerHelper Multiplayer { get; }
        public ITranslationHelper Translation { get; }

        // Kept for the SwitchSMAPI internal wiring (not part of upstream IModHelper).
        internal IManifest ModManifest { get; }

        public SmapiModHelper(
            string                           modDirectory,
            SwitchSMAPI.Framework.IManifest  internalManifest,
            InternalEventManager             eventManager,
            InternalInputHelper              inputHelper,
            InternalLogManager               logManager,
            string                           globalDataRoot)
        {
            DirectoryPath = modDirectory;
            string modId = internalManifest.UniqueID;
            ModManifest = new SmapiManifestAdapter(internalManifest);

            InternalMonitor monitor = logManager.GetMonitor(internalManifest.Name);
            var contentInner = new InternalContentHelper(modDirectory, modId, monitor);
            var dataInner    = new InternalDataHelper(modDirectory, modId, globalDataRoot, monitor);
            var reflInner    = new InternalReflector();
            var transInner   = new InternalTranslation(modDirectory, monitor);
            var mpInner      = new InternalMultiplayer(modId, monitor);

            Events          = new SmapiModEvents(eventManager, inputHelper);
            ConsoleCommands = new SmapiCommandHelper(modId);
            GameContent     = new SmapiGameContentHelper(contentInner, monitor, modId);
            ModContent      = new SmapiModContentHelper(contentInner, modId);
            ContentPacks    = new SmapiContentPackHelper(modDirectory, modId, monitor, globalDataRoot);
            Data            = new SmapiDataHelper(dataInner);
            Input           = new SmapiInputHelper(inputHelper, modId);
            Reflection      = new SmapiReflectionHelper(reflInner, modId);
            ModRegistry     = new SmapiModRegistry(modId);
            Multiplayer     = new SmapiMultiplayerHelper(mpInner, modId);
            Translation     = new SmapiTranslationHelper(transInner, modId);
        }

        public TConfig ReadConfig<TConfig>() where TConfig : class, new() {
            string path = Path.Combine(DirectoryPath, "config.json");
            if (!File.Exists(path)) return new TConfig();
            try {
                return JsonConvert.DeserializeObject<TConfig>(File.ReadAllText(path), ConfigJson)
                    ?? new TConfig();
            } catch {
                return new TConfig();
            }
        }

        public void WriteConfig<TConfig>(TConfig config) where TConfig : class, new() {
            string path = Path.Combine(DirectoryPath, "config.json");
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(path, JsonConvert.SerializeObject(config, ConfigJson));
        }
    }
}
