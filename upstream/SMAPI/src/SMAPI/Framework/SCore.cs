using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
#if SMAPI_FOR_WINDOWS
using Microsoft.Win32;
#endif
using Newtonsoft.Json;
using Pathoschild.Http.Client;
using StardewModdingAPI.Enums;
using StardewModdingAPI.Events;
using StardewModdingAPI.Framework.Content;
using StardewModdingAPI.Hosting;
using StardewModdingAPI.Framework.ContentManagers;
using StardewModdingAPI.Framework.Deprecations;
using StardewModdingAPI.Framework.Events;
using StardewModdingAPI.Framework.Exceptions;
using StardewModdingAPI.Framework.Input;
using StardewModdingAPI.Framework.Logging;
using StardewModdingAPI.Framework.Models;
using StardewModdingAPI.Framework.ModHelpers;
using StardewModdingAPI.Framework.ModLoading;
using StardewModdingAPI.Framework.Networking;
using StardewModdingAPI.Framework.Reflection;
using StardewModdingAPI.Framework.Rendering;
using StardewModdingAPI.Framework.Serialization;
using StardewModdingAPI.Framework.StateTracking.Snapshots;
using StardewModdingAPI.Framework.Utilities;
using StardewModdingAPI.Integrations.GenericModConfigMenu;
using StardewModdingAPI.Internal;
using StardewModdingAPI.Toolkit;
using StardewModdingAPI.Toolkit.Framework.Clients.WebApi;
using StardewModdingAPI.Toolkit.Framework.ModBlacklistData;
using StardewModdingAPI.Toolkit.Framework.ModData;
using StardewModdingAPI.Toolkit.Serialization;
using StardewModdingAPI.Toolkit.Utilities;
using StardewModdingAPI.Toolkit.Utilities.PathLookups;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Mods;
using StardewValley.Objects;
using StardewValley.SDKs;
using xTile.Display;
using LanguageCode = StardewValley.LocalizedContentManager.LanguageCode;
#if !SMAPI_NO_JIT
using MiniMonoModHotfix = MonoMod.Utils.MiniMonoModHotfix;
#endif
using PathUtilities = StardewModdingAPI.Toolkit.Utilities.PathUtilities;

namespace StardewModdingAPI.Framework;

/// <summary>The core class which initializes and manages SMAPI.</summary>
internal class SCore : IDisposable
{
    /*********
    ** Fields
    *********/
    /****
    ** Low-level components
    ****/
    /// <summary>A state which indicates whether SMAPI should exit immediately and any pending initialization should be cancelled.</summary>
    private ExitState ExitState;

    /// <summary>Whether the game should exit immediately and any pending initialization should be cancelled.</summary>
    private bool IsExiting => this.ExitState != ExitState.None;

    /// <summary>Manages the SMAPI console window and log file.</summary>
    private readonly LogManager LogManager;

    /// <summary>The core logger and monitor for SMAPI.</summary>
    private Monitor Monitor => this.LogManager.Monitor;

    /// <summary>Simplifies access to private game code.</summary>
    private readonly Reflector Reflection = new();

    /// <summary>Encapsulates access to SMAPI core translations.</summary>
    private readonly Translator Translator = new();

    /// <summary>The mod toolkit used for generic mod interactions.</summary>
    private readonly ModToolkit Toolkit = new();

    /// <summary>The SMAPI configuration settings.</summary>
    private SConfig Settings;

    /// <summary>The static catalog of mods baked into a no-JIT host image, or <c>null</c> for the normal desktop mod-loading path.</summary>
    private readonly IBakedModCatalog? ModCatalog;

    /****
    ** Higher-level components
    ****/
    /// <summary>Manages console commands.</summary>
    private readonly CommandManager CommandManager;

    /// <summary>The underlying game instance.</summary>
    private SGameRunner Game = null!; // initialized very early

    /// <summary>SMAPI's content manager.</summary>
    private ContentCoordinator ContentCore = null!; // initialized very early

    /// <summary>The game's core multiplayer utility for the main player.</summary>
    private SMultiplayer Multiplayer = null!; // initialized very early

    /// <summary>Tracks the installed mods.</summary>
    /// <remarks>This is initialized after the game starts.</remarks>
    private readonly ModRegistry ModRegistry = new();

    /// <summary>Manages SMAPI events for mods.</summary>
    private readonly EventManager EventManager;

    /****
    ** State
    ****/
    /// <summary>The path to search for mods.</summary>
    private string ModsPath => Constants.ModsPath;

    /// <summary>The override to apply for <see cref="SConfig.DeveloperMode"/>, or <c>null</c> to use the value from the settings file.</summary>
    private readonly bool? OverrideDeveloperMode;

    /// <summary>Whether the game is currently running.</summary>
    private bool IsGameRunning;

    /// <summary>Whether the program has been disposed.</summary>
    private bool IsDisposed;

    /// <summary>Whether the next content manager requested by the game will be for <see cref="Game1.content"/>.</summary>
    private bool NextContentManagerIsMain;

    /// <summary>Whether post-game-startup initialization has been performed.</summary>
    private bool IsInitialized;

    /// <summary>Whether the game has initialized for any custom languages from <c>Data/AdditionalLanguages</c>.</summary>
    private bool AreCustomLanguagesInitialized;

    /// <summary>Whether the player just returned to the title screen.</summary>
    public bool JustReturnedToTitle { get; set; }

    /// <summary>The last language set by the game.</summary>
    private (string Locale, LanguageCode Code) LastLanguage { get; set; } = ("", LanguageCode.en);

    /// <summary>The maximum number of consecutive attempts SMAPI should make to recover from a per-instance update error.</summary>
    private readonly Countdown UpdateCrashTimer = new(60); // 60 ticks = roughly one second

    /// <summary>The maximum number of consecutive attempts SMAPI should make to recover from an outer update-pipeline error.</summary>
    private readonly Countdown OuterUpdateCrashTimer = new(60); // 60 ticks = roughly one second

    /// <summary>Throttles repeated identical update-pipeline error logs (outer and per-instance catches).</summary>
    private readonly ErrorThrottle UpdateErrorThrottle = new(10_000);

    /// <summary>Throttles repeated identical base-update error logs.</summary>
    private readonly ErrorThrottle BaseUpdateErrorThrottle = new(10_000);

    /// <summary>Throttles repeated identical save-failure logs.</summary>
    private readonly ErrorThrottle SaveErrorThrottle = new(10_000);

    /// <summary>Number of consecutive ticks where the game's base update threw.</summary>
    private int BaseUpdateErrorStreak;

    /// <summary>Whether the persistent base-update failure was already reported for the current failure streak.</summary>
    private bool BaseUpdateCrashReported;

    /// <summary>Whether the persistent overridden-update failure was already reported for the current failure streak.</summary>
    private bool UpdateCrashReported;

    /// <summary>The game mode observed on the previous per-instance update tick (used to detect a save failure transition to mode 9).</summary>
    private byte PreviousGameMode;

    /// <summary>The maximum loader-pump steps per game tick before yielding the frame (keeps the applet responsive while a save load task runs).</summary>
    private const int LoaderMaxIterationsPerTick = 2_000;

    /// <summary>The maximum time a save-load step may stay unchanged before the pump is aborted to the title screen.</summary>
    private const int LoaderStallTimeoutMs = 30_000;

    /// <summary>Whether a loader pump session is active (state survives frame yields so the stall watchdog accumulates across ticks).</summary>
    private bool LoaderPumpStarted;

    /// <summary>The <c>Game1.currentLoader</c> instance being pumped, used to detect a new loader session.</summary>
    private object? LoaderPumpLoader;

    /// <summary>The last <c>currentLoader.Current</c> step observed in the active loader session.</summary>
    private int? LoaderLastStep;

    /// <summary>The monotonic timestamp when <see cref="LoaderLastStep"/> last changed.</summary>
    private long LoaderLastStepChangedAt;

    /// <summary>Whether the "yielding the frame" message was already logged for the current loader session.</summary>
    private bool LoaderYieldLogged;

    /// <summary>Whether the loading screen is pinned open by the current loader session.</summary>
    private bool LoaderPumpHeld;

    /// <summary>Whether <see cref="LoadStage.SaveParsed"/> was already raised for the current loader session.</summary>
    private bool LoaderSaveParsed;

    /// <summary>A list of queued commands to parse and execute.</summary>
    private readonly CommandQueue RawCommandQueue = new();

    /// <summary>A list of commands to execute on each screen.</summary>
    private readonly PerScreen<List<QueuedCommand>> ScreenCommandQueue = new(() => []);

    /// <summary>The last <see cref="ProcessTicksElapsed"/> for which display events were raised.</summary>
    private readonly PerScreen<uint> LastRenderEventTick = new();


    /*********
    ** Accessors
    *********/
    /// <summary>Manages deprecation warnings.</summary>
    /// <remarks>This is initialized after the game starts. This is accessed directly because it's not part of the normal class model.</remarks>
    internal static DeprecationManager DeprecationManager { get; private set; } = null!; // initialized in constructor, which happens before other code can access it

    /// <summary>The singleton instance.</summary>
    /// <remarks>This is only intended for use by external code.</remarks>
    internal static SCore Instance { get; private set; } = null!; // initialized in constructor, which happens before other code can access it

    /// <summary>The number of game update ticks which have already executed. This is similar to <see cref="Game1.ticks"/>, but incremented more consistently for every tick.</summary>
    internal static uint TicksElapsed { get; private set; }

    /// <summary>A specialized form of <see cref="TicksElapsed"/> which is incremented each time SMAPI performs a processing tick (whether that's a game update, one wait cycle while synchronizing code, etc).</summary>
    internal static uint ProcessTicksElapsed { get; private set; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="modsPath">The path to search for mods.</param>
    /// <param name="writeToConsole">Whether to output log messages to the console.</param>
    /// <param name="overrideDeveloperMode">The override to apply for <see cref="SConfig.DeveloperMode"/>, or <c>null</c> to use the value from the settings file.</param>
    /// <param name="modCatalog">The static catalog of mods baked into a no-JIT host image, or <c>null</c> for the normal desktop mod-loading path.</param>
    public SCore(string modsPath, bool writeToConsole, bool? overrideDeveloperMode, IBakedModCatalog? modCatalog = null)
    {
        SCore.Instance = this;
        this.ModCatalog = modCatalog;

        // init paths
        this.VerifyPath(modsPath);
        this.VerifyPath(Constants.LogDir);
        Constants.ModsPath = modsPath;

        // init log file
        this.PurgeNormalLogs();
        string logPath = this.GetLogPath();

        // init settings
        this.OverrideDeveloperMode = overrideDeveloperMode;
        this.ReloadSettings();

        // init basics
        this.LogManager = new LogManager(logPath: logPath, colorSchemeId: this.Settings.ConsoleColorScheme, colorConfig: this.Settings.ConsoleColorSchemes, writeToConsole: writeToConsole, verboseLogging: this.Settings.VerboseLogging, isDeveloperMode: this.Settings.DeveloperMode, getScreenIdForLog: this.GetScreenIdForLog);
        this.CommandManager = new CommandManager(this.Monitor);
        this.EventManager = new EventManager(this.ModRegistry);
        SCore.DeprecationManager = new DeprecationManager(this.Monitor, this.ModRegistry);
        SDate.Translations = this.Translator;

        // log SMAPI/OS info
        this.LogManager.LogIntro(modsPath, this.Settings.GetCustomSettings());

        // validate platform
#if SMAPI_FOR_WINDOWS
        if (Constants.Platform != Platform.Windows)
        {
            this.Monitor.Log("Oops! You're running Windows, but this version of SMAPI is for Linux or macOS. Please reinstall SMAPI to fix this.", LogLevel.Error);
            this.LogManager.PressAnyKeyToExit();
        }
#else
            if (Constants.Platform == Platform.Windows)
            {
                this.Monitor.Log($"Oops! You're running {Constants.Platform}, but this version of SMAPI is for Windows. Please reinstall SMAPI to fix this.", LogLevel.Error);
                this.LogManager.PressAnyKeyToExit();
            }
#endif
    }

    /// <summary>Launch SMAPI.</summary>
    [SecurityCritical]
    public void RunInteractively()
    {
        // initialize SMAPI
        try
        {
            JsonConverter[] converters =
            [
                new ColorConverter(),
                new KeybindConverter(),
                new PointConverter(),
                new Vector2Converter(),
                new RectangleConverter()
            ];
            foreach (JsonConverter converter in converters)
                this.Toolkit.JsonHelper.JsonSettings.Converters.Add(converter);

            // add error handlers
            AppDomain.CurrentDomain.UnhandledException += (_, e) => this.Monitor.Log($"Critical app domain exception: {e.ExceptionObject}", LogLevel.Error);

            // add more lenient assembly resolver
#if !SMAPI_NO_JIT
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) => AssemblyLoader.ResolveAssembly(e.Name);
#endif

            // hook locale event
            LocalizedContentManager.OnLanguageChange += _ => this.OnLocaleChanged();

            // check content integrity
            // we start this before initializing the game, in case content issues crash its initialization
#if !SMAPI_NO_JIT
            Task.Run(this.LogContentIntegrityIssues);
#endif

            // override game
            this.Multiplayer = new SMultiplayer(this.Monitor, this.EventManager, this.Toolkit.JsonHelper, this.ModRegistry, this.OnModMessageReceived, this.Settings.LogNetworkTraffic);
            SGame.CreateContentManagerImpl = this.CreateContentManager; // must be static since the game accesses it before the SGame constructor is called
            this.Game = new SGameRunner(
                monitor: this.Monitor,
                reflection: this.Reflection,
                modHooks: new SModHooks(
                    parent: new ModHooks(),
                    beforeNewDayAfterFade: this.OnNewDayAfterFade,
                    onStageChanged: this.OnLoadStageChanged,
                    onRenderingStep: this.OnRenderingStep,
                    onRenderedStep: this.OnRenderedStep,
                    monitor: this.Monitor
                ),
                gameLogger: new SGameLogger(this.GetMonitorForGame()),
                multiplayer: this.Multiplayer,
                exitGameImmediately: this.ExitGameImmediately,

                onGameContentLoaded: this.OnInstanceContentLoaded,
                onLoadStageChanged: this.OnLoadStageChanged,
                onGameUpdating: this.OnGameUpdating,
                onPlayerInstanceUpdating: this.OnPlayerInstanceUpdating,
                onPlayerInstanceRendered: this.OnRendered,
                onGameExiting: this.OnGameExiting
            );
            GameRunner.instance = this.Game;

            // fix Harmony for mods
#if !SMAPI_NO_JIT
            if (this.Settings.FixHarmony)
                MiniMonoModHotfix.Apply();
#endif

            // set window titles
            this.UpdateWindowTitles();
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"SMAPI failed to initialize: {ex.GetLogSummary()}", LogLevel.Error);
            ErrorOverlayBridge.NotifyError("SMAPI failed to start", ex.Message, 30_000);
            this.TryShowFatalFrame("SMAPI START FAILED", ex);
            this.LogManager.PressAnyKeyToExit();
            return;
        }

        // log basic info
        this.LogManager.HandleMarkerFiles();
        this.LogManager.LogSettingsHeader(this.Settings);

        // set window titles
        this.UpdateWindowTitles();

        // start game
        this.Monitor.Log("Waiting for game to launch...", LogLevel.Debug);
        try
        {
            this.IsGameRunning = true;
            StardewValley.Program.releaseBuild = true; // game's debug logic interferes with SMAPI opening the game window
            this.Game.Run();
            this.Dispose(isError: false);
        }
        catch (NoSuitableGraphicsDeviceException ex)
        {
            string? graphicsCardName = this.TryGetGraphicsDeviceName();
            string suggestedFix = Constants.TargetPlatform == GamePlatform.Windows
                ? "You can usually fix this by running SMAPI on your dedicated graphics card. See instructions here:"
                : "See common fixes here:";

            this.Monitor.Log($"Your graphics card{(graphicsCardName != null ? $" ({graphicsCardName})" : "")} isn't compatible with Stardew Valley. {suggestedFix} https://smapi.io/troubleshoot/no-suitable-gpu\n\nTechnical details:\n{ex.GetLogSummary()}", LogLevel.Error);
            this.TryShowFatalFrame("GRAPHICS ERROR", ex);
            this.LogManager.PressAnyKeyToExit();
            this.Dispose(isError: true);
        }
        catch (Exception ex)
        {
            // Once Dispose() ran (e.g. OnExiting during a normal game shutdown), the log stream is already
            // closed: LogFatalLaunchError would itself throw ObjectDisposedException and make a clean exit
            // look like a bootstrap failure. Report the exception through the host/console instead.
            if (this.IsDisposed)
            {
#if SMAPI_NO_JIT
                PlatformHost.Current.LogSink?.Invoke($"SMAPI: exception during shutdown: {ex.GetLogSummary()}");
#else
                Console.Error.WriteLine($"SMAPI: exception during shutdown: {ex.GetLogSummary()}");
#endif
                return;
            }

            this.LogManager.LogFatalLaunchError(ex);
            ErrorOverlayBridge.NotifyError("Game failed to launch", ex.Message, 30_000);
            this.TryShowFatalFrame("GAME FAILED TO LAUNCH", ex);
            this.LogManager.PressAnyKeyToExit();
            this.Dispose(isError: true);
        }
    }

#if SMAPI_NO_JIT
    /// <summary>Launch SMAPI embedded in a no-JIT host using the given host integration and baked mod catalog.</summary>
    /// <param name="host">The host integration (paths, logging, exit callback, optional input hooks).</param>
    /// <param name="catalog">The static catalog of mods baked into the host image.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="host"/> or <paramref name="catalog"/> is <c>null</c>.</exception>
    public static void RunEmbedded(IPlatformHost host, IBakedModCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(catalog);

        PlatformHost.Apply(host);
        using SCore core = new(host.ModsPath, host.WriteToConsole, overrideDeveloperMode: null, modCatalog: catalog);
        core.RunInteractively();
    }
#endif

    /// <summary>Get the core logger and monitor on behalf of the game.</summary>
    [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used via reflection")]
    public IMonitor GetMonitorForGame()
    {
        return this.LogManager.MonitorForGame;
    }

    /// <summary>Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.</summary>
    [SuppressMessage("ReSharper", "ConditionalAccessQualifierIsNonNullableAccordingToAPIContract", Justification = "May be disposed before SMAPI is fully initialized.")]
    public void Dispose()
    {
        this.Dispose(isError: true); // if we got here, SMAPI didn't detect the exit before it happened
    }

    /// <summary>Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.</summary>
    /// <param name="isError">Whether the process is exiting due to an error or crash.</param>
    [SuppressMessage("ReSharper", "ConditionalAccessQualifierIsNonNullableAccordingToAPIContract", Justification = "May be disposed before SMAPI is fully initialized.")]
    public void Dispose(bool isError)
    {
        // skip if already disposed
        if (this.IsDisposed)
            return;
        this.IsDisposed = true;
        this.Monitor.Log("Disposing...");

        // dispose mod data
        foreach (IModMetadata mod in this.ModRegistry.GetAll())
        {
            try
            {
                (mod.Mod as IDisposable)?.Dispose();
            }
            catch (Exception ex)
            {
                mod.LogAsMod($"Mod failed during disposal: {ex.GetLogSummary()}.", LogLevel.Warn);
            }
        }

        // dispose core components
        this.IsGameRunning = false;
        if (this.ExitState == ExitState.None || isError)
            this.ExitState = isError ? ExitState.Crash : ExitState.GameExit;
        this.ContentCore?.Dispose();
        this.Game?.Dispose();
        if (!isError)
            this.LogManager.ClearCrashMarker(); // a clean exit must not leave a stale "previous session crashed" marker
        this.LogManager.Dispose(); // dispose last to allow for any last-second log messages

        // clean up SDK
        // This avoids Steam connection errors when it exits unexpectedly. The game avoids this
        // by killing the entire process, but we can't set the error code if we do that.
        try
        {
            FieldInfo? field = typeof(StardewValley.Program).GetField("_sdk", BindingFlags.NonPublic | BindingFlags.Static);
            SDKHelper? sdk = field?.GetValue(null) as SDKHelper;
            sdk?.Shutdown();
        }
        catch
        {
            // well, at least we tried
        }

        // end game with error code
        // This helps the OS decide whether to keep the window open (e.g. Windows may keep it open on error).
        int exitCode = this.ExitState == ExitState.Crash ? 1 : 0;
#if SMAPI_NO_JIT
        // return control to the embedded host/launcher instead of terminating the process
        PlatformHost.Current.Exit(exitCode);
#else
        Environment.Exit(exitCode);
#endif
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Initialize mods before the first game asset is loaded. At this point the core content managers are loaded (so mods can load their own assets), but the game is mostly uninitialized.</summary>
    private void InitializeBeforeFirstAssetLoaded()
    {
        if (this.IsExiting)
        {
            this.Monitor.Log("SMAPI shutting down: aborting initialization.", LogLevel.Warn);
            return;
        }

        // init TMX support
        xTile.Format.FormatManager.Instance.RegisterMapFormat(new TMXTile.TMXFormat(Game1.tileSize / Game1.pixelZoom, Game1.tileSize / Game1.pixelZoom, Game1.pixelZoom, Game1.pixelZoom));

        // load mod data
        ModToolkit toolkit = new();
#if SMAPI_NO_JIT
        ModDatabase modDatabase = this.LoadModDatabaseForNoJit(toolkit);
#else
        ModDatabase modDatabase = toolkit.GetModDatabase(Constants.ApiMetadataPath);

        // load 'malicious mods' blacklist
        ModBlacklist? modBlacklist = null;
        if (File.Exists(Constants.ApiBlacklistFetchedPath) && File.GetLastWriteTimeUtc(Constants.ApiBlacklistFetchedPath) > File.GetLastWriteTimeUtc(Constants.ApiBlacklistPath))
        {
            try
            {
                modBlacklist = toolkit.GetModBlacklist(Constants.ApiBlacklistFetchedPath);
                Constants.ApiBlacklistActualPath = Constants.ApiBlacklistFetchedPath;
            }
            catch (Exception ex)
            {
                this.Monitor.Log("Couldn't load mod blacklist fetched from the SMAPI web server. Defaulting to the version included with the SMAPI install.", LogLevel.Warn);
                this.Monitor.Log(ex.GetLogSummary());
            }
        }
        if (modBlacklist is null)
        {
            modBlacklist = toolkit.GetModBlacklist(Constants.ApiBlacklistPath);
            Constants.ApiBlacklistActualPath = Constants.ApiBlacklistPath;
        }

        // check for malicious loose files
        this.Monitor.Log("Scanning for malicious files...");
        {
            bool foundMaliciousFiles = false;

            foreach ((string filePath, LooseFileBlacklistEntryModel match) in modBlacklist.CheckLooseFiles(this.ModsPath))
            {
                foundMaliciousFiles = true;

                this.Monitor.LogFatal("Malicious mod file detected.");
                this.Monitor.Log($"File path: '{filePath}'", LogLevel.Error);
                this.Monitor.Newline();
                this.Monitor.Log(match.Message ?? "This file has been flagged as malicious. You should immediately delete the mod containing the file, and perform a full anti-malware scan of your computer to be safe.", LogLevel.Error);
            }

            if (foundMaliciousFiles)
                this.LogManager.PressAnyKeyToExit();
        }
#endif

        // load mods
        {
            this.Monitor.Log("Loading mod metadata...", LogLevel.Debug);
            ModResolver resolver = new();

#if !SMAPI_NO_JIT
            // log loose files
            {
                string[] looseFiles = new DirectoryInfo(this.ModsPath).GetFiles().Select(p => p.Name).ToArray();
                if (looseFiles.Any())
                {
                    if (looseFiles.Any(name => name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                    {
                        this.Monitor.Log($"Detected mod files directly inside the '{Path.GetFileName(this.ModsPath)}' folder. These will be ignored. Each mod must have its own subfolder instead.", LogLevel.Error);
                    }

                    this.Monitor.Log($"  Ignored loose files: {string.Join(", ", looseFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))}");
                }
            }

            // load manifests
            IModMetadata[] mods = resolver.ReadManifests(toolkit, this.ModsPath, modBlacklist, modDatabase, useCaseInsensitiveFilePaths: this.Settings.UseCaseInsensitivePaths).ToArray();
#else
            // load manifests from the bake-time catalog (no filesystem mod scan or runtime DLL loading)
            IBakedModCatalog catalog = this.ModCatalog ?? throw new InvalidOperationException($"Can't load mods in this no-JIT build because no {nameof(IBakedModCatalog)} was provided to {nameof(SCore)}.");
            this.Monitor.Log($"Using baked mod catalog ({catalog.Mods.Count} entr{(catalog.Mods.Count == 1 ? "y" : "ies")}).");
            this.Monitor.Log(HarmonyPlanRegistry.GetSummary(), LogLevel.Info);
            IModMetadata[] mods = this.ReadBakedModManifests(catalog, modDatabase);
#endif

            // filter out ignored mods
            foreach (IModMetadata mod in mods.Where(p => p.IsIgnored))
                this.Monitor.Log($"  Skipped {mod.GetRelativePathWithRoot()} (folder name starts with a dot).");
            mods = mods.Where(p => !p.IsIgnored).ToArray();

            // validate manifests
#if SMAPI_NO_JIT
            resolver.ValidateManifests(mods, Constants.ApiVersion, Constants.GameVersion, toolkit.GetUpdateUrl, getFileLookup: this.GetFileLookup, validateFilesExist: false);
#else
            resolver.ValidateManifests(mods, Constants.ApiVersion, Constants.GameVersion, toolkit.GetUpdateUrl, getFileLookup: this.GetFileLookup);
#endif

            // apply load order customizations
            if (this.Settings.ModsToLoadEarly.Any() || this.Settings.ModsToLoadLate.Any())
            {
                HashSet<string> installedIds = new(mods.Select(p => p.Manifest?.UniqueID).Where(p => p is not null)!, StringComparer.OrdinalIgnoreCase);

                string[] missingEarlyMods = this.Settings.ModsToLoadEarly.Where(id => !installedIds.Contains(id)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
                string[] missingLateMods = this.Settings.ModsToLoadLate.Where(id => !installedIds.Contains(id)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
                string[] duplicateMods = this.Settings.ModsToLoadLate.Where(id => this.Settings.ModsToLoadEarly.Contains(id)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

                if (missingEarlyMods.Any())
                    this.Monitor.Log($"  The 'smapi-internal/config.json' file lists mod IDs in {nameof(this.Settings.ModsToLoadEarly)} which aren't installed: '{string.Join("', '", missingEarlyMods)}'.", LogLevel.Warn);
                if (missingLateMods.Any())
                    this.Monitor.Log($"  The 'smapi-internal/config.json' file lists mod IDs in {nameof(this.Settings.ModsToLoadLate)} which aren't installed: '{string.Join("', '", missingLateMods)}'.", LogLevel.Warn);
                if (duplicateMods.Any())
                    this.Monitor.Log($"  The 'smapi-internal/config.json' file lists mod IDs which are in both {nameof(this.Settings.ModsToLoadEarly)} and {nameof(this.Settings.ModsToLoadLate)}: '{string.Join("', '", duplicateMods)}'. These will be loaded early.", LogLevel.Warn);

                mods = resolver.ApplyLoadOrderOverrides(mods, this.Settings.ModsToLoadEarly, this.Settings.ModsToLoadLate);
            }

            // load mods
            mods = resolver.ProcessDependencies(mods, modDatabase).ToArray();
            this.LoadMods(mods, this.Toolkit.JsonHelper, this.ContentCore, modDatabase);

            // check for software likely to cause issues
            this.CheckForSoftwareConflicts();

            // check for updates
#if !SMAPI_NO_JIT
            _ = this.CheckForUpdatesAsync(mods); // ignore task since the main thread doesn't need to wait for it
#endif

            // register config menu with Generic Mod Config Menu
            if (this.Settings.EnableConfigMenu)
                new GenericModConfigMenuIntegration(this.Monitor, this.Translator, () => this.Settings, this.ReloadSettings).Register(this.ModRegistry);
        }

        // update window titles
        this.UpdateWindowTitles();
    }

    /// <summary>Raised after the game finishes initializing.</summary>
    private void OnGameInitialized()
    {
#if SMAPI_NO_JIT
        // no console input loop in an embedded host
        this.Monitor.VerboseLog($"Game initialized (game running: {this.IsGameRunning}).");
#else
        // start SMAPI console
        if (this.Settings.ListenForConsoleInput)
        {
            new Thread(
                () => this.LogManager.RunConsoleInputLoop(
                    commandManager: this.CommandManager,
                    reloadTranslations: this.ReloadTranslations,
                    handleInput: input => this.RawCommandQueue.Add(input),
                    continueWhile: () => this.IsGameRunning && !this.IsExiting
                )
            ).Start();
        }
#endif
    }

    /// <summary>Raised after an instance finishes loading its initial content.</summary>
    private void OnInstanceContentLoaded()
    {
        // override map display device
        if (Constants.GameVersion.IsOlderThan("1.6.15"))
            Game1.mapDisplayDevice = this.GetMapDisplayDevice_OBSOLETE();

        // log GPU info
#if SMAPI_FOR_WINDOWS
        this.Monitor.Log($"Running on GPU: {this.TryGetGraphicsDeviceName() ?? "<unknown>"}");
#endif
    }

    /// <summary>Raised when the game is updating its state (roughly 60 times per second).</summary>
    /// <param name="gameTime">A snapshot of the game timing state.</param>
    private void OnGameUpdating(GameTime gameTime)
    {
        long profileStart = UpdateProfiler.Begin();
        try
        {
            this.OnGameUpdatingImpl(gameTime);
        }
        finally
        {
            UpdateProfiler.End(UpdateProfileSlot.OgTotal, profileStart);
        }
    }

    /// <summary>Run the game update pipeline (the body of <see cref="OnGameUpdating"/>).</summary>
    /// <param name="gameTime">A snapshot of the game timing state.</param>
    private void OnGameUpdatingImpl(GameTime gameTime)
    {
        try
        {
            long profileStart = UpdateProfiler.Begin();

            /*********
            ** Safe queued work
            *********/
            // print warnings/alerts
            SCore.DeprecationManager.PrintQueued();

            /*********
            ** First-tick initialization
            *********/
            if (!this.IsInitialized)
            {
                this.IsInitialized = true;
                this.OnGameInitialized();
            }

            /*********
            ** Special cases
            *********/
            // Abort if SMAPI is exiting.
            if (this.IsExiting)
            {
                this.Monitor.Log("SMAPI shutting down: aborting update.");
                return;
            }

            /*********
            ** Prevent Harmony debug mode
            *********/
#if !SMAPI_NO_JIT
            if (HarmonyLib.Harmony.DEBUG && this.Settings.SuppressHarmonyDebugMode)
            {
                HarmonyLib.Harmony.DEBUG = false;
                this.Monitor.LogOnce("A mod enabled Harmony debug mode, which impacts performance and creates a file on your desktop. SMAPI will try to keep it disabled. (You can allow debug mode by editing the smapi-internal/config.json file.)", LogLevel.Warn);
            }
#endif

            /*********
            ** Parse commands
            *********/
            if (this.RawCommandQueue.TryDequeue(out string[]? rawCommands))
            {
                foreach (string rawInput in rawCommands)
                {
                    // parse command
                    string? name;
                    string[]? args;
                    Command? command;
                    int screenId;
                    try
                    {
                        if (!this.CommandManager.TryParse(rawInput, out name, out args, out command, out screenId))
                        {
                            this.Monitor.Log($"Unknown command '{(!string.IsNullOrWhiteSpace(name) ? name : rawInput)}'; type 'help' for a list of available commands.", LogLevel.Error);
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        this.Monitor.Log($"Failed parsing that command:\n{ex.GetLogSummary()}", LogLevel.Error);
                        continue;
                    }

                    // queue command for screen
                    this.ScreenCommandQueue.GetValueForScreen(screenId).Add(new(command, name, args));
                }
            }


            UpdateProfiler.End(UpdateProfileSlot.OgPre, profileStart);

            /*********
            ** Run game update
            *********/
            this.Game.RunBaseUpdate(gameTime);

            /*********
            ** Reset outer crash timer
            *********/
            long profilePost = UpdateProfiler.Begin();
            this.OuterUpdateCrashTimer.Reset();
            UpdateProfiler.End(UpdateProfileSlot.OgPost, profilePost);
        }
        catch (Exception ex)
        {
            // log error (throttled per error key so a persistent error doesn't flood the SD log)
            string key = "outer|" + ex.GetType().FullName + "|" + ex.Message;
            if (this.UpdateErrorThrottle.ShouldLog(key, out int suppressed))
            {
                string suppressedText = suppressed > 0 ? $" (same error repeated {suppressed} more time(s) in the last 10s; repeats are throttled)" : "";
                this.Monitor.Log($"An error occurred in the overridden update loop: {ex.GetLogSummary()}{suppressedText}", LogLevel.Error);
                ErrorOverlayBridge.NotifyError("Update error", ex.Message, 15_000);
            }

            // report a persistent failure with a live toast instead of exiting silently; keep the game running
            if (!this.OuterUpdateCrashTimer.Decrement())
            {
                this.ReportUpdateCrash("The game crashed when updating, and SMAPI was unable to recover the game.");
                this.OuterUpdateCrashTimer.Reset();
            }
        }
        finally
        {
            SCore.TicksElapsed++;
            SCore.ProcessTicksElapsed++;
        }
    }

    /// <summary>Raised when the game instance for a local player is updating (once per <see cref="OnGameUpdating"/> per player).</summary>
    /// <param name="instance">The game instance being updated.</param>
    /// <param name="gameTime">A snapshot of the game timing state.</param>
    private void OnPlayerInstanceUpdating(SGame instance, GameTime gameTime)
    {
        long profileStart = UpdateProfiler.Begin();
        try
        {
            this.OnPlayerInstanceUpdatingImpl(instance, gameTime);
        }
        finally
        {
            UpdateProfiler.End(UpdateProfileSlot.OpiTotal, profileStart);
        }
    }

    /// <summary>Run the per-instance update pipeline (the body of <see cref="OnPlayerInstanceUpdating"/>).</summary>
    /// <param name="instance">The game instance being updated.</param>
    /// <param name="gameTime">A snapshot of the game timing state.</param>
    private void OnPlayerInstanceUpdatingImpl(SGame instance, GameTime gameTime)
    {
        EventManager events = this.EventManager;
        bool verbose = this.Monitor.IsVerbose;

        try
        {
            long profileStart = UpdateProfiler.Begin();

            /*********
            ** Reapply overrides
            *********/
            if (this.JustReturnedToTitle)
            {
                if (Game1.mapDisplayDevice is not SDisplayDevice && Constants.GameVersion.IsOlderThan("1.6.15"))
                    Game1.mapDisplayDevice = this.GetMapDisplayDevice_OBSOLETE();

                this.JustReturnedToTitle = false;
            }
            UpdateProfiler.End(UpdateProfileSlot.OpiPre, profileStart);

            /*********
            ** Execute commands
            *********/
            profileStart = UpdateProfiler.Begin();
            var commandQueue = this.ScreenCommandQueue.Value;
            if (commandQueue.Count > 0)
            {
                foreach ((Command? command, string? name, string[]? args) in commandQueue)
                {
                    try
                    {
                        command.Callback.Invoke(name, args);
                    }
                    catch (Exception ex)
                    {
                        if (command.Mod != null)
                            command.Mod.LogAsMod($"Mod failed handling that command:\n{ex.GetLogSummary()}", LogLevel.Error);
                        else
                            this.Monitor.Log($"Failed handling that command:\n{ex.GetLogSummary()}", LogLevel.Error);
                    }
                }
                commandQueue.Clear();
            }
            UpdateProfiler.End(UpdateProfileSlot.OpiCommands, profileStart);


            /*********
            ** Update input
            *********/
            // This should *always* run, even when suppressing mod events, since the game uses
            // this too. For example, doing this after mod event suppression would prevent the
            // user from doing anything on the overnight shipping screen.
            profileStart = UpdateProfiler.Begin();
            SInputState inputState = instance.Input;
            if (this.Game.IsActive)
                inputState.TrueUpdate();
            UpdateProfiler.End(UpdateProfileSlot.OpiInput, profileStart);

            /*********
            ** Special cases
            *********/
            profileStart = UpdateProfiler.Begin();
            // Run async tasks synchronously to avoid issues due to mod events triggering
            // concurrently with game code. The pump is bounded per tick and has a stall watchdog so
            // a stalled load task can never hard-freeze the main thread silently.
            bool loadYielded = false;
            if (Game1.currentLoader != null)
            {
                if (!this.LoaderPumpStarted || !ReferenceEquals(this.LoaderPumpLoader, Game1.currentLoader))
                {
                    this.EndLoaderPumpSession();
                    this.LoaderPumpStarted = true;
                    this.LoaderPumpLoader = Game1.currentLoader;
                    this.LoaderLastStep = null;
                    this.LoaderSaveParsed = false;
                    this.LoaderYieldLogged = false;
                    this.LoaderLastStepChangedAt = Environment.TickCount64;

                    // Keep the loading screen visible across frame draws while the pump yields, and start a
                    // "LOADING SAVE" session immediately so the save read/deserialize phase is covered too.
                    LoadingProgress.Hold();
                    this.LoaderPumpHeld = true;
                    this.ShowSaveLoadingScreen();
                    ErrorOverlayBridge.DismissAll(); // stale toasts from the previous session must not leak into a new load
                    this.Monitor.Log("Game loader synchronizing...", Monitor.ContextLogLevel);
                }
                else if (!LoadingProgress.Active)
                {
                    this.ShowSaveLoadingScreen();
                }

                bool loadFailed = false;
                bool loadTimedOut = false;
                int iterations = 0;

                try
                {
                    while (true)
                    {
                        // Check the watchdog on every tick before calling into the game, so a stalled load that
                        // keeps yielding frames still times out instead of restarting its 30 s budget each tick.
                        if (Environment.TickCount64 - this.LoaderLastStepChangedAt >= LoaderStallTimeoutMs)
                        {
                            loadTimedOut = true;
                            break;
                        }

                        Game1.game1.UpdateTitleScreenDuringLoadingMode();
                        SCore.ProcessTicksElapsed++;

                        // raise load stage changed
                        int? step = Game1.currentLoader?.Current;
                        if (step != this.LoaderLastStep)
                        {
                            this.LoaderLastStep = step;
                            this.LoaderLastStepChangedAt = Environment.TickCount64;
                        }

                        switch (step)
                        {
                            case 20 when (!this.LoaderSaveParsed && SaveGame.loaded != null):
                                this.LoaderSaveParsed = true;
                                this.OnLoadStageChanged(LoadStage.SaveParsed);
                                break;

                            case 36:
                                this.OnLoadStageChanged(LoadStage.SaveLoadedBasicInfo);
                                break;

                            case 50:
                                this.OnLoadStageChanged(LoadStage.SaveLoadedLocations);
                                break;

                            default:
                                if (Game1.gameMode == Game1.playingGameMode)
                                    this.OnLoadStageChanged(LoadStage.Preloaded);
                                break;
                        }

                        if (step is null)
                            break; // done

                        iterations++;
                        if (Environment.TickCount64 - this.LoaderLastStepChangedAt >= LoaderStallTimeoutMs)
                        {
                            loadTimedOut = true;
                            break;
                        }

                        if (iterations >= LoaderMaxIterationsPerTick)
                        {
                            // Yield the frame so the applet keeps drawing/polling HOME while the background load task runs;
                            // the next update tick resumes the pump.
                            if (!this.LoaderYieldLogged)
                            {
                                this.LoaderYieldLogged = true;
                                this.Monitor.VerboseLog("Game loader still running; yielding the frame until the load task finishes.");
                            }

                            // Fall through to the loading-mode base update below so the title screen keeps updating
                            // while the load task runs on its worker thread; the next tick resumes the pump.
                            loadYielded = true;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    loadFailed = true;
                    this.Monitor.Log($"An error occurred while loading a save: {ex.GetLogSummary()}", LogLevel.Error);
                    ErrorOverlayBridge.Notify("Save load failed", "Could not load the save - returning to title. See the SMAPI log.", isError: true, 25_000);
                }

                if (!loadYielded)
                {
                    if (loadTimedOut)
                    {
                        this.Monitor.Log($"Save load timed out after {LoaderStallTimeoutMs / 1000}s without progress; returning to the title screen.", LogLevel.Error);
                        ErrorOverlayBridge.Notify("Save load timed out", "Returning to title - see the SMAPI log", isError: true, 25_000);
                        this.ClearCurrentLoaderAndReturnToTitle();
                    }
                    else if (loadFailed)
                    {
                        this.ClearCurrentLoaderAndReturnToTitle();
                    }
                    else if (Game1.currentLoader is null && Game1.gameMode != Game1.playingGameMode)
                    {
                        // The loader finished but the game never entered playing mode: the save is corrupt or rejected.
                        string detail = "";
                        try
                        {
                            detail = Game1.debugOutput ?? "";
                        }
                        catch
                        {
                            // game field unavailable; use generic summary
                        }

                        this.Monitor.Log($"Save failed to load: {(detail.Length > 0 ? detail : "unknown error (see previous log lines)")}", LogLevel.Error);
                        ErrorOverlayBridge.Notify("Save failed to load", detail.Length > 0 ? detail : "Could not load the save - returning to title. See the SMAPI log.", isError: true, 25_000);
                    }

                    this.Monitor.Log("Game loader done.", Monitor.ContextLogLevel);
                    this.EndLoaderPumpSession();
                }
            }
            else if (this.LoaderPumpStarted)
            {
                this.EndLoaderPumpSession();
            }

            // Detect a save failure transition: vanilla leaves gameMode == 9 and writes the reason to debugOutput
            // (previously only a DEBUG log line, while the save menu reported success).
            try
            {
                byte currentGameMode = Game1.gameMode;
                if (this.PreviousGameMode == Game1.playingGameMode && currentGameMode == 9)
                {
                    string detail = Game1.debugOutput ?? "";
                    this.Monitor.Log($"Save failed - progress was NOT saved: {(detail.Length > 0 ? detail : "unknown error (see previous log lines)")}", LogLevel.Error);
                    ErrorOverlayBridge.Notify("Save failed", "Progress was NOT saved - details in the SMAPI log", isError: true, 25_000);

                    // Vanilla leaves gameMode at 9 after a failed save, which pauses gameplay; restore playing mode
                    // (and release a stuck save menu, including the one owned by ShippingMenu) so the player can keep playing.
                    this.CloseStuckSaveMenu();
                    this.ClearSaveEventLatches(instance);
                    try
                    {
                        SaveGame.IsProcessing = false;
                    }
                    catch
                    {
                        // best-effort recovery
                    }

                    try
                    {
                        Game1.game1.IsSaving = false;
                    }
                    catch
                    {
                        // best-effort recovery
                    }

                    try
                    {
                        Game1.gameMode = Game1.playingGameMode;
                        currentGameMode = Game1.playingGameMode;
                    }
                    catch
                    {
                        // keep the game's mode if it can't be restored
                    }
                }

                this.PreviousGameMode = currentGameMode;
            }
            catch
            {
                // game state unavailable; ignore
            }

            // While a background task is in progress, the game may make changes to the game
            // state while mods are running their code. This is risky, because data changes can
            // conflict (e.g. collection changed during enumeration errors) and data may change
            // unexpectedly from one mod instruction to the next.
            //
            // Therefore, we can just run Game1.Update here without raising any SMAPI events. There's
            // a small chance that the task will finish after we defer but before the game checks,
            // which means technically events should be raised, but the effects of missing one
            // update tick are negligible and not worth the complications of bypassing Game1.Update.
            if (Game1.gameMode == Game1.loadingMode)
            {
                UpdateProfiler.End(UpdateProfileSlot.OpiSpecial, profileStart);
                long profileTickPre = UpdateProfiler.Begin();
                events.UnvalidatedUpdateTicking.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPre, profileTickPre);
                long profileUpdate = UpdateProfiler.Begin();
                instance.RunBaseUpdate(gameTime);
                UpdateProfiler.End(UpdateProfileSlot.GameUpdate, profileUpdate);
                long profileTickPost = UpdateProfiler.Begin();
                events.UnvalidatedUpdateTicked.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPost, profileTickPost);
                return;
            }

            if (loadYielded)
            {
                UpdateProfiler.End(UpdateProfileSlot.OpiSpecial, profileStart);
                return;
            }

            // Raise minimal events while saving.
            // While the game is writing to the save file in the background, mods can unexpectedly
            // fail since they don't have exclusive access to resources (e.g. collection changed
            // during enumeration errors). To avoid problems, events are not invoked while a save
            // is in progress. It's safe to raise SaveEvents.BeforeSave as soon as the menu is
            // opened (since the save hasn't started yet), but all other events should be suppressed.
            if (Context.IsSaving())
            {
                // raise before-create
                if (!Context.IsWorldReady && !instance.IsBetweenCreateEvents)
                {
                    instance.IsBetweenCreateEvents = true;
                    this.Monitor.Log("Context: before save creation.", Monitor.ContextLogLevel);
                    events.SaveCreating.RaiseEmpty();
                }

                // raise before-save
                if (Context.IsWorldReady && !instance.IsBetweenSaveEvents)
                {
                    instance.IsBetweenSaveEvents = true;
                    this.Monitor.Log("Context: before save.", Monitor.ContextLogLevel);
                    events.Saving.RaiseEmpty();
                }

                // suppress non-save events
                UpdateProfiler.End(UpdateProfileSlot.OpiSpecial, profileStart);
                long profileTickPre = UpdateProfiler.Begin();
                events.UnvalidatedUpdateTicking.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPre, profileTickPre);
                long profileUpdate = UpdateProfiler.Begin();
                Exception? saveError = null;
                try
                {
                    instance.RunBaseUpdate(gameTime);
                }
                catch (Exception ex)
                {
                    // A faulted save task / serializer exception must not escape this branch (the generic
                    // base-update catch is after the early return): recover the stuck save UI here.
                    saveError = ex;
                }
                UpdateProfiler.End(UpdateProfileSlot.GameUpdate, profileUpdate);
                if (saveError is not null)
                    this.RecoverFailedSave(instance, saveError);
                long profileTickPost = UpdateProfiler.Begin();
                events.UnvalidatedUpdateTicked.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPost, profileTickPost);
                return;
            }

            /*********
            ** Update context
            *********/
            bool wasWorldReady = Context.IsWorldReady;
            if ((Context.IsWorldReady && !Context.IsSaveLoaded) || Game1.exitToTitle)
            {
                Context.IsWorldReady = false;
                instance.AfterLoadTimer.Reset();
            }
            else if (Context.IsSaveLoaded && instance.AfterLoadTimer.Current > 0 && Game1.currentLocation != null)
            {
                if (Game1.dayOfMonth != 0) // wait until new-game intro finishes (world not fully initialized yet)
                    instance.AfterLoadTimer.Decrement();
                Context.IsWorldReady = instance.AfterLoadTimer.Current == 0;
            }
            UpdateProfiler.End(UpdateProfileSlot.OpiSpecial, profileStart);

            /*********
            ** Update watchers
            **   (Watchers need to be updated, checked, and reset in one go so we can detect any changes mods make in event handlers.)
            *********/
            profileStart = UpdateProfiler.Begin();
            instance.Watchers.Update();
            UpdateProfiler.End(UpdateProfileSlot.WatchUpdate, profileStart);
            profileStart = UpdateProfiler.Begin();
            instance.WatcherSnapshot.Update(instance.Watchers);
            UpdateProfiler.End(UpdateProfileSlot.WatchSnapshot, profileStart);
            profileStart = UpdateProfiler.Begin();
            instance.Watchers.Reset();
            UpdateProfiler.End(UpdateProfileSlot.WatchReset, profileStart);
            WatcherSnapshot state = instance.WatcherSnapshot;

            /*********
            ** Pre-update events
            *********/
            {
                profileStart = UpdateProfiler.Begin();
                /*********
                ** Save created/loaded events
                *********/
                if (instance.IsBetweenCreateEvents)
                {
                    // raise after-create
                    instance.IsBetweenCreateEvents = false;
                    this.Monitor.Log($"Context: after save creation, starting {Game1.currentSeason} {Game1.dayOfMonth} Y{Game1.year}.", Monitor.ContextLogLevel);
                    this.OnLoadStageChanged(LoadStage.CreatedSaveFile);
                    events.SaveCreated.RaiseEmpty();
                }

                if (instance.IsBetweenSaveEvents)
                {
                    // raise after-save
                    instance.IsBetweenSaveEvents = false;
                    this.Monitor.Log($"Context: after save, starting {Game1.currentSeason} {Game1.dayOfMonth} Y{Game1.year}.", Monitor.ContextLogLevel);
                    events.Saved.RaiseEmpty();
                    events.DayStarted.RaiseEmpty();
                }

                /*********
                ** Locale changed events
                *********/
                if (state.Locale.IsChanged)
                    this.Monitor.Log($"Context: locale set to {state.Locale.New} ({this.ContentCore.GetLocaleCode(state.Locale.New)}).", Monitor.ContextLogLevel);

                /*********
                ** Load / return-to-title events
                *********/
                if (wasWorldReady && !Context.IsWorldReady)
                    this.OnLoadStageChanged(LoadStage.None);
                else if (Context.IsWorldReady && Context.LoadStage != LoadStage.Ready)
                {
                    // print context
                    string context = $"Context: loaded save '{Constants.SaveFolderName}', starting {Game1.currentSeason} {Game1.dayOfMonth} Y{Game1.year}, locale set to {this.ContentCore.GetLocale()}.";
                    if (Context.IsMultiplayer)
                    {
                        int onlineCount = Game1.getOnlineFarmers().Count();
                        context += $" {(Context.IsMainPlayer ? "Main player" : "Farmhand")} with {onlineCount} {(onlineCount == 1 ? "player" : "players")} online.";
                    }
                    else
                        context += " Single-player.";

                    this.Monitor.Log(context, Monitor.ContextLogLevel);

                    // add context to window titles
                    this.UpdateWindowTitles();

                    // raise events
                    this.OnLoadStageChanged(LoadStage.Ready);
                    events.SaveLoaded.RaiseEmpty();
                    events.DayStarted.RaiseEmpty();
                }
                UpdateProfiler.End(UpdateProfileSlot.PreSave, profileStart);

                /*********
                ** Window events
                *********/
                profileStart = UpdateProfiler.Begin();
                // Here we depend on the game's viewport instead of listening to the Window.Resize
                // event because we need to notify mods after the game handles the resize, so the
                // game's metadata (like Game1.viewport) are updated. That's a bit complicated
                // since the game adds & removes its own handler on the fly.
                if (state.WindowSize.IsChanged)
                {
                    if (verbose)
                        this.Monitor.Log($"Events: window size changed to {state.WindowSize.New}.", Monitor.ContextLogLevel);

                    if (events.WindowResized.HasListeners)
                        events.WindowResized.Raise(new WindowResizedEventArgs(state.WindowSize.Old, state.WindowSize.New));
                }
                UpdateProfiler.End(UpdateProfileSlot.PreWindow, profileStart);

                /*********
                ** Input events (if window has focus)
                *********/
                profileStart = UpdateProfiler.Begin();
                if (this.Game.IsActive)
                {
                    // raise events
                    bool isChatInput = Game1.IsChatting || (Context.IsMultiplayer && Context.IsWorldReady && Game1.activeClickableMenu == null && Game1.currentMinigame == null && inputState.IsAnyDown(Game1.options.chatButton));
                    if (!isChatInput)
                    {
                        ICursorPosition cursor = instance.Input.CursorPosition;

                        // raise cursor moved event
                        if (state.Cursor.IsChanged && events.CursorMoved.HasListeners)
                            events.CursorMoved.Raise(new CursorMovedEventArgs(state.Cursor.Old!, state.Cursor.New!));

                        // raise mouse wheel scrolled
                        if (state.MouseWheelScroll.IsChanged)
                        {
                            if (verbose)
                                this.Monitor.Log($"Events: mouse wheel scrolled to {state.MouseWheelScroll.New}.");

                            if (events.MouseWheelScrolled.HasListeners)
                                events.MouseWheelScrolled.Raise(new MouseWheelScrolledEventArgs(cursor, state.MouseWheelScroll.Old, state.MouseWheelScroll.New));
                        }

                        // raise input button events
                        if (inputState.ButtonStates.Count > 0)
                        {
                            if (events.ButtonsChanged.HasListeners)
                                events.ButtonsChanged.Raise(new ButtonsChangedEventArgs(cursor, inputState));

                            bool raisePressed = events.ButtonPressed.HasListeners;
                            bool raiseReleased = events.ButtonReleased.HasListeners;
                            bool logInput = verbose || Monitor.ForceLogContext;

                            if (logInput || raisePressed || raiseReleased)
                            {
                                foreach ((SButton button, SButtonState status) in inputState.ButtonStates)
                                {
                                    switch (status)
                                    {
                                        case SButtonState.Pressed:
                                            if (logInput)
                                                this.Monitor.Log($"Events: button {button} pressed.", Monitor.ContextLogLevel);

                                            if (raisePressed)
                                                events.ButtonPressed.Raise(new ButtonPressedEventArgs(button, cursor, inputState));
                                            break;

                                        case SButtonState.Released:
                                            if (logInput)
                                                this.Monitor.Log($"Events: button {button} released.", Monitor.ContextLogLevel);

                                            if (raiseReleased)
                                                events.ButtonReleased.Raise(new ButtonReleasedEventArgs(button, cursor, inputState));
                                            break;
                                    }
                                }
                            }
                        }
                    }
                }
                UpdateProfiler.End(UpdateProfileSlot.PreInput, profileStart);

                /*********
                ** Menu events
                *********/
                profileStart = UpdateProfiler.Begin();
                if (state.ActiveMenu.IsChanged)
                {
                    IClickableMenu? was = state.ActiveMenu.Old;
                    IClickableMenu? now = state.ActiveMenu.New;

                    if (verbose || Monitor.ForceLogContext)
                        this.Monitor.Log($"Context: menu changed from {was?.GetType().FullName ?? "none"} to {now?.GetType().FullName ?? "none"}.", Monitor.ContextLogLevel);

                    // raise menu events
                    if (events.MenuChanged.HasListeners)
                        events.MenuChanged.Raise(new MenuChangedEventArgs(was, now));
                }
                UpdateProfiler.End(UpdateProfileSlot.PreMenu, profileStart);

                /*********
                ** World & player events
                *********/
                profileStart = UpdateProfiler.Begin();
                if (Context.IsWorldReady)
                {
                    bool raiseWorldEvents = !state.SaveId.IsChanged; // don't report changes from unloaded => loaded

                    // location list changes
                    if (state.Locations.LocationList.IsChanged && (events.LocationListChanged.HasListeners || verbose))
                    {
                        var added = state.Locations.LocationList.Added.ToArray();
                        var removed = state.Locations.LocationList.Removed.ToArray();

                        if (verbose)
                        {
                            string addedText = added.Any() ? string.Join(", ", added.Select(p => p.Name)) : "none";
                            string removedText = removed.Any() ? string.Join(", ", removed.Select(p => p.Name)) : "none";
                            this.Monitor.Log($"Context: location list changed (added {addedText}; removed {removedText}).", Monitor.ContextLogLevel);
                        }

                        if (events.LocationListChanged.HasListeners)
                            events.LocationListChanged.Raise(new LocationListChangedEventArgs(added, removed));
                    }

                    // raise location contents changed
                    if (raiseWorldEvents)
                    {
                        if (UpdateTuning.FastUpdate)
                        {
                            // only the locations whose snapshot changed this tick
                            List<LocationSnapshot> changedLocations = state.Locations.ChangedLocations;
                            for (int i = 0; i < changedLocations.Count; i++)
                                this.RaiseLocationChangedEvents(changedLocations[i], events);
                        }
                        else
                        {
                            foreach (LocationSnapshot locState in state.Locations.Locations)
                                this.RaiseLocationChangedEvents(locState, events);
                        }
                    }

                    // raise time changed
                    if (raiseWorldEvents && state.Time.IsChanged)
                    {
                        if (verbose)
                            this.Monitor.Log($"Context: time changed to {state.Time.New}.", Monitor.ContextLogLevel);

                        if (events.TimeChanged.HasListeners)
                            events.TimeChanged.Raise(new TimeChangedEventArgs(state.Time.Old, state.Time.New));
                    }

                    // raise player events
                    if (raiseWorldEvents)
                    {
                        PlayerSnapshot playerState = state.CurrentPlayer!; // not null at this point
                        Farmer player = playerState.Player;

                        // raise current location changed
                        if (playerState.Location.IsChanged)
                        {
                            if (verbose)
                                this.Monitor.Log($"Context: set location to {playerState.Location.New}.", Monitor.ContextLogLevel);

                            if (events.Warped.HasListeners)
                                events.Warped.Raise(new WarpedEventArgs(player, playerState.Location.Old!, playerState.Location.New!));
                        }

                        // raise player leveled up a skill
                        bool raiseLevelChanged = events.LevelChanged.HasListeners;
                        if (verbose || raiseLevelChanged)
                        {
                            foreach ((SkillType skill, var value) in playerState.Skills)
                            {
                                if (!value.IsChanged)
                                    continue;

                                if (verbose)
                                    this.Monitor.Log($"Events: player skill '{skill}' changed from {value.Old} to {value.New}.", Monitor.ContextLogLevel);

                                if (raiseLevelChanged)
                                    events.LevelChanged.Raise(new LevelChangedEventArgs(player, skill, value.Old, value.New));
                            }
                        }

                        // raise player inventory changed
                        if (playerState.Inventory.IsChanged)
                        {
                            if (verbose)
                                this.Monitor.Log("Events: player inventory changed.", Monitor.ContextLogLevel);

                            if (events.InventoryChanged.HasListeners)
                            {
                                SnapshotItemListDiff inventory = playerState.Inventory;
                                events.InventoryChanged.Raise(new InventoryChangedEventArgs(player, added: inventory.Added, removed: inventory.Removed, quantityChanged: inventory.QuantityChanged));
                            }
                        }
                    }
                }
                UpdateProfiler.End(UpdateProfileSlot.PreWorld, profileStart);

                /*********
                ** Game update
                *********/
                profileStart = UpdateProfiler.Begin();
                // game launched (not raised for secondary players in split-screen mode)
                if (instance.IsFirstTick && !Context.IsGameLaunched)
                {
                    Context.IsGameLaunched = true;

                    if (events.GameLaunched.HasListeners)
                        events.GameLaunched.Raise(new GameLaunchedEventArgs());
                }

                // preloaded
                if (Context.IsSaveLoaded && Context.LoadStage != LoadStage.Loaded && Context.LoadStage != LoadStage.Ready && Game1.dayOfMonth != 0)
                    this.OnLoadStageChanged(LoadStage.Loaded);

                // additional languages initialized
                if (!this.AreCustomLanguagesInitialized && TitleMenu.ticksUntilLanguageLoad < 0)
                {
                    this.AreCustomLanguagesInitialized = true;
                    this.ContentCore.OnAdditionalLanguagesInitialized();
                }
                UpdateProfiler.End(UpdateProfileSlot.PreGame, profileStart);
            }

            /*********
            ** Game update tick
            *********/
            {
                long profileTickPre = UpdateProfiler.Begin();
                bool isOneSecond = SCore.TicksElapsed % 60 == 0;
                events.UnvalidatedUpdateTicking.RaiseEmpty();
                events.UpdateTicking.RaiseEmpty();
                if (isOneSecond)
                    events.OneSecondUpdateTicking.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPre, profileTickPre);
                try
                {
                    long profileApply = UpdateProfiler.Begin();
                    instance.Input.ApplyOverrides(); // if mods added any new overrides since the update, process them now
                    UpdateProfiler.End(UpdateProfileSlot.ApplyOverrides, profileApply);
                    long profileUpdate = UpdateProfiler.Begin();
                    instance.RunBaseUpdate(gameTime);
                    UpdateProfiler.End(UpdateProfileSlot.GameUpdate, profileUpdate);
                    this.BaseUpdateErrorStreak = 0;
                    this.BaseUpdateCrashReported = false;
                }
                catch (Exception ex)
                {
                    this.BaseUpdateErrorStreak++;

                    // A faulted save task / serializer exception would otherwise leave SaveGameMenu (or the
                    // nested SaveGameMenu of ShippingMenu) stuck on "Saving..." forever: show one save-error
                    // toast, clear the save-event latches and close the stuck menu so the player can continue.
                    if (Context.IsSaving())
                    {
                        this.RecoverFailedSave(instance, ex);
                    }
                    else
                    {
                        string key = "base|" + ex.GetType().FullName + "|" + ex.Message;
                        if (this.BaseUpdateErrorThrottle.ShouldLog(key, out int suppressed))
                        {
                            string suppressedText = suppressed > 0 ? $" (same error repeated {suppressed} more time(s) in the last 10s; repeats are throttled)" : "";
                            this.LogManager.MonitorForGame.Log($"An error occurred in the base update loop: {ex.GetLogSummary()}{suppressedText}", LogLevel.Error);
                            ErrorOverlayBridge.NotifyError("Game error", ex.Message, 15_000);
                        }
                    }

                    // Report a persistent update failure once per streak (not every 60 failing ticks).
                    if (this.BaseUpdateErrorStreak >= 60 && !this.BaseUpdateCrashReported)
                    {
                        this.BaseUpdateCrashReported = true;
                        this.Monitor.LogFatal("The game crashed when updating (the base update loop failed 60 times in a row). Keeping the game running and showing an error toast; see the SMAPI log.");
                        ErrorOverlayBridge.Notify("Game update error", "Update failed repeatedly - see the SMAPI log", isError: true, 30_000);
                        this.LogManager.WriteCrashLog();
                    }
                }

                long profileTickPost = UpdateProfiler.Begin();
                events.UnvalidatedUpdateTicked.RaiseEmpty();
                events.UpdateTicked.RaiseEmpty();
                if (isOneSecond)
                    events.OneSecondUpdateTicked.RaiseEmpty();
                UpdateProfiler.End(UpdateProfileSlot.TickPost, profileTickPost);
            }

            /*********
            ** Update events
            *********/
            long profileTail = UpdateProfiler.Begin();
            this.UpdateCrashTimer.Reset();
            this.UpdateCrashReported = false;
            UpdateProfiler.End(UpdateProfileSlot.OpiTail, profileTail);
        }
        catch (Exception ex)
        {
            // log error (throttled per error key)
            string key = "instance|" + ex.GetType().FullName + "|" + ex.Message;
            if (this.UpdateErrorThrottle.ShouldLog(key, out int suppressed))
            {
                string suppressedText = suppressed > 0 ? $" (same error repeated {suppressed} more time(s) in the last 10s; repeats are throttled)" : "";
                this.Monitor.Log($"An error occurred in the overridden update loop: {ex.GetLogSummary()}{suppressedText}", LogLevel.Error);
                ErrorOverlayBridge.NotifyError("Update error", ex.Message, 15_000);
            }

            // report a persistent failure with a live toast instead of exiting silently; keep the game running
            if (!this.UpdateCrashTimer.Decrement())
            {
                if (!this.UpdateCrashReported)
                {
                    this.UpdateCrashReported = true;
                    this.ReportUpdateCrash("The game crashed when updating, and SMAPI was unable to recover the game.");
                }
                this.UpdateCrashTimer.Reset();
            }
        }
    }

    /// <summary>Raise the per-location list/chest change events for a location snapshot.</summary>
    /// <param name="locState">The location snapshot to report.</param>
    /// <param name="events">The event manager.</param>
    private void RaiseLocationChangedEvents(LocationSnapshot locState, EventManager events)
    {
        GameLocation location = locState.Location;

        // buildings changed
        if (locState.Buildings.IsChanged && events.BuildingListChanged.HasListeners)
            events.BuildingListChanged.Raise(new BuildingListChangedEventArgs(location, locState.Buildings.Added, locState.Buildings.Removed));

        // debris changed
        if (locState.Debris.IsChanged && events.DebrisListChanged.HasListeners)
            events.DebrisListChanged.Raise(new DebrisListChangedEventArgs(location, locState.Debris.Added, locState.Debris.Removed));

        // large terrain features changed
        if (locState.LargeTerrainFeatures.IsChanged && events.LargeTerrainFeatureListChanged.HasListeners)
            events.LargeTerrainFeatureListChanged.Raise(new LargeTerrainFeatureListChangedEventArgs(location, locState.LargeTerrainFeatures.Added, locState.LargeTerrainFeatures.Removed));

        // NPCs changed
        if (locState.Npcs.IsChanged && events.NpcListChanged.HasListeners)
            events.NpcListChanged.Raise(new NpcListChangedEventArgs(location, locState.Npcs.Added, locState.Npcs.Removed));

        // objects changed
        if (locState.Objects.IsChanged && events.ObjectListChanged.HasListeners)
            events.ObjectListChanged.Raise(new ObjectListChangedEventArgs(location, locState.Objects.Added, locState.Objects.Removed));

        // chest items changed
        if (events.ChestInventoryChanged.HasListeners)
        {
            foreach ((Chest chest, SnapshotItemListDiff diff) in locState.ChestItems)
                events.ChestInventoryChanged.Raise(new ChestInventoryChangedEventArgs(chest, location, added: diff.Added, removed: diff.Removed, quantityChanged: diff.QuantityChanged));
        }

        // terrain features changed
        if (locState.TerrainFeatures.IsChanged && events.TerrainFeatureListChanged.HasListeners)
            events.TerrainFeatureListChanged.Raise(new TerrainFeatureListChangedEventArgs(location, locState.TerrainFeatures.Added, locState.TerrainFeatures.Removed));

        // furniture changed
        if (locState.Furniture.IsChanged && events.FurnitureListChanged.HasListeners)
            events.FurnitureListChanged.Raise(new FurnitureListChangedEventArgs(location, locState.Furniture.Added, locState.Furniture.Removed));
    }

    /// <summary>Handle the game changing locale.</summary>
    private void OnLocaleChanged()
    {
        this.ContentCore.OnLocaleChanged();

        // get locale
        string locale = this.ContentCore.GetLocale();
        LanguageCode languageCode = this.ContentCore.Language;

        // update core translations
        this.Translator.SetLocale(locale, languageCode);

        // update mod translation helpers
        foreach (IModMetadata mod in this.ModRegistry.GetAll())
        {
            TranslationHelper translations = mod.Translations!; // not null at this point
            translations.SetLocale(locale, languageCode);

            foreach (ContentPack contentPack in mod.GetFakeContentPacks())
                contentPack.TranslationImpl.SetLocale(locale, languageCode);
        }

        // raise event
        if (this.EventManager.LocaleChanged.HasListeners)
        {
            this.EventManager.LocaleChanged.Raise(
                new LocaleChangedEventArgs(
                    oldLanguage: this.LastLanguage.Code,
                    oldLocale: this.LastLanguage.Locale,
                    newLanguage: languageCode,
                    newLocale: locale
                )
            );
        }
        this.LastLanguage = (locale, languageCode);
    }

    /// <summary>Raised when the low-level stage while loading a save changes.</summary>
    /// <param name="newStage">The new load stage.</param>
    internal void OnLoadStageChanged(LoadStage newStage)
    {
        // nothing to do
        if (newStage == Context.LoadStage)
            return;

        // update data
        LoadStage oldStage = Context.LoadStage;
        Context.LoadStage = newStage;
        if (this.Monitor.IsVerbose || Monitor.ForceLogContext)
            this.Monitor.Log($"Context: load stage changed to {newStage}", Monitor.ContextLogLevel);

        // handle stages
        switch (newStage)
        {
            case LoadStage.ReturningToTitle:
                this.Monitor.Log("Context: returning to title", Monitor.ContextLogLevel);
                this.OnReturningToTitle();
                break;

            case LoadStage.None:
                this.JustReturnedToTitle = true;
                this.UpdateWindowTitles();
                ErrorOverlayBridge.DismissAll();
                break;

            case LoadStage.Loaded:
                // override chat box
                Game1.onScreenMenus.Remove(Game1.chatBox);
                Game1.onScreenMenus.Add(Game1.chatBox = new SChatBox(this.LogManager.MonitorForGame));
                break;
        }

        // raise events
        EventManager events = this.EventManager;
        if (events.LoadStageChanged.HasListeners)
            events.LoadStageChanged.Raise(new LoadStageChangedEventArgs(oldStage, newStage));
        if (newStage == LoadStage.None)
            events.ReturnedToTitle.RaiseEmpty();
    }

    /// <summary>Raised when the game starts a render step in the draw loop.</summary>
    /// <param name="step">The render step being started.</param>
    /// <param name="spriteBatch">The sprite batch being drawn (which might not always be open yet).</param>
    /// <param name="renderTarget">The render target being drawn.</param>
    private void OnRenderingStep(RenderSteps step, SpriteBatch spriteBatch, RenderTarget2D? renderTarget)
    {
        EventManager events = this.EventManager;

        // raise 'Rendering' before first event
        if (this.LastRenderEventTick.Value != SCore.TicksElapsed)
        {
            this.RaiseRenderEvent(events.Rendering, spriteBatch, renderTarget);
            this.LastRenderEventTick.Value = SCore.TicksElapsed;
        }

        // raise other events
        switch (step)
        {
            case RenderSteps.World:
                this.RaiseRenderEvent(events.RenderingWorld, spriteBatch, renderTarget);
                break;

            case RenderSteps.Menu:
                this.RaiseRenderEvent(events.RenderingActiveMenu, spriteBatch, renderTarget);
                break;

            case RenderSteps.HUD:
                this.RaiseRenderEvent(events.RenderingHud, spriteBatch, renderTarget);
                break;
        }

        // raise generic rendering stage event
        if (events.RenderingStep.HasListeners)
            this.RaiseRenderEvent(events.RenderingStep, spriteBatch, renderTarget, RenderingStepEventArgs.Instance(step));
    }

    /// <summary>Raised when the game finishes a render step in the draw loop.</summary>
    /// <param name="step">The render step being started.</param>
    /// <param name="spriteBatch">The sprite batch being drawn (which might not always be open yet).</param>
    /// <param name="renderTarget">The render target being drawn.</param>
    private void OnRenderedStep(RenderSteps step, SpriteBatch spriteBatch, RenderTarget2D? renderTarget)
    {
        var events = this.EventManager;

        switch (step)
        {
            case RenderSteps.World:
                this.RaiseRenderEvent(events.RenderedWorld, spriteBatch, renderTarget);
                break;

            case RenderSteps.Menu:
                this.RaiseRenderEvent(events.RenderedActiveMenu, spriteBatch, renderTarget);
                break;

            case RenderSteps.HUD:
                this.RaiseRenderEvent(events.RenderedHud, spriteBatch, renderTarget);
                break;
        }

        // raise generic rendering stage event
        if (events.RenderedStep.HasListeners)
            this.RaiseRenderEvent(events.RenderedStep, spriteBatch, renderTarget, RenderedStepEventArgs.Instance(step));
    }

    /// <summary>Raised after an instance finishes a draw loop.</summary>
    /// <param name="renderTarget">The render target being drawn to the screen.</param>
    private void OnRendered(RenderTarget2D renderTarget)
    {
        this.RaiseRenderEvent(this.EventManager.Rendered, Game1.spriteBatch, renderTarget);
    }

    /// <summary>Raise a rendering/rendered event, temporarily opening the given sprite batch if needed to let mods draw to it.</summary>
    /// <typeparam name="TEventArgs">The event args type to construct.</typeparam>
    /// <param name="event">The event to raise.</param>
    /// <param name="spriteBatch">The sprite batch being drawn to the screen.</param>
    /// <param name="renderTarget">The render target being drawn to the screen.</param>
    private void RaiseRenderEvent<TEventArgs>(ManagedEvent<TEventArgs> @event, SpriteBatch spriteBatch, RenderTarget2D? renderTarget)
        where TEventArgs : EventArgs, new()
    {
        this.RaiseRenderEvent(@event, spriteBatch, renderTarget, Singleton<TEventArgs>.Instance);
    }

    /// <summary>Raise a rendering/rendered event, temporarily opening the given sprite batch if needed to let mods draw to it.</summary>
    /// <typeparam name="TEventArgs">The event args type to construct.</typeparam>
    /// <param name="event">The event to raise.</param>
    /// <param name="spriteBatch">The sprite batch being drawn to the screen.</param>
    /// <param name="renderTarget">The render target being drawn to the screen.</param>
    /// <param name="eventArgs">The event arguments to pass to the event.</param>
    private void RaiseRenderEvent<TEventArgs>(ManagedEvent<TEventArgs> @event, SpriteBatch spriteBatch, RenderTarget2D? renderTarget, TEventArgs eventArgs)
        where TEventArgs : EventArgs
    {
        if (!@event.HasListeners)
            return;

        bool wasOpen = spriteBatch.IsOpen(this.Reflection);
        bool hadRenderTarget = Game1.graphics.GraphicsDevice.RenderTargetCount > 0;

        if (!hadRenderTarget && !Game1.IsOnMainThread())
            return; // can't set render target on background thread

        try
        {
            if (!wasOpen)
                Game1.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

            if (!hadRenderTarget)
            {
                renderTarget ??= Game1.game1.uiScreen?.IsDisposed != true
                    ? Game1.game1.uiScreen
                    : Game1.nonUIRenderTarget;

                if (renderTarget != null)
                    Game1.SetRenderTarget(renderTarget);
            }

            @event.Raise(eventArgs);
        }
        finally
        {
            if (!wasOpen)
                spriteBatch.End();

            if (!hadRenderTarget && renderTarget != null)
                Game1.SetRenderTarget(null);
        }
    }

    /// <summary>A callback invoked before <see cref="Game1.newDayAfterFade"/> runs.</summary>
    protected void OnNewDayAfterFade()
    {
        this.EventManager.DayEnding.RaiseEmpty();

        this.Reflection.NewCacheInterval();
    }

    /// <summary>A callback invoked after an asset is fully loaded through a content manager.</summary>
    /// <param name="contentManager">The content manager through which the asset was loaded.</param>
    /// <param name="assetName">The asset name that was loaded.</param>
    private void OnAssetLoaded(IContentManager contentManager, IAssetName assetName)
    {
        if (this.EventManager.AssetReady.HasListeners)
        {
            this.ContentCore.MarkAssetReadyUsed();
            this.EventManager.AssetReady.Raise(new AssetReadyEventArgs(assetName, assetName.GetBaseAssetName()));
        }
    }

    /// <summary>A callback invoked after assets have been invalidated from the content cache.</summary>
    /// <param name="assetNames">The invalidated asset names.</param>
    private void OnAssetsInvalidated(IList<IAssetName> assetNames)
    {
        if (this.EventManager.AssetsInvalidated.HasListeners)
            this.EventManager.AssetsInvalidated.Raise(new AssetsInvalidatedEventArgs(assetNames, assetNames.Select(p => p.GetBaseAssetName())));
    }

    /// <summary>Reload the SMAPI settings.</summary>
    /// <exception cref="InvalidOperationException">The intern</exception>
    [MemberNotNull(nameof(SCore.Settings))]
    private void ReloadSettings()
    {
        JsonSerializerSettings deserializerSettings = new() { NullValueHandling = NullValueHandling.Ignore };

        // load default settings
        SConfig? settings = null;
#if SMAPI_NO_JIT
        if (File.Exists(Constants.ApiConfigPath))
            settings = this.TryReadConfigFile<SConfig>(Constants.ApiConfigPath);
        if (settings is null)
            settings = SConfig.CreateNoJitDefaults();
#else
        if (File.Exists(Constants.ApiConfigPath))
            settings = this.TryReadConfigFile<SConfig>(Constants.ApiConfigPath);
        if (settings is null)
        {
            if (this.Settings is null)
                throw new InvalidOperationException("The 'smapi-internal/config.json' file is missing or invalid. You can reinstall SMAPI to fix this.");

            this.Monitor.Log("Could not load updated settings from the 'smapi-internal/config.json' file. Keeping the settings as-is.", LogLevel.Warn);
            return;
        }
#endif

        // load user settings (a broken user override is quarantined and skipped instead of aborting launch)
        if (File.Exists(Constants.ApiUserConfigPath))
            settings = this.TryPopulateUserConfig(Constants.ApiUserConfigPath, settings, deserializerSettings);
        if (File.Exists(Constants.ApiModGroupConfigPath))
            settings = this.TryPopulateUserConfig(Constants.ApiModGroupConfigPath, settings, deserializerSettings);
        if (this.OverrideDeveloperMode.HasValue)
            settings.OverrideDeveloperMode(this.OverrideDeveloperMode.Value);
#if SMAPI_NO_JIT
        // force settings which require desktop runtime features unavailable in a no-JIT embedded host
        settings.FixHarmony = false;
        settings.CheckForUpdates = false;
        settings.CheckForBlacklistUpdates = false;
        settings.CheckContentIntegrity = false;
        settings.ListenForConsoleInput = false;
        settings.EnableConfigMenu = false;
        settings.RewriteMods = false;
        settings.ParanoidWarnings = false;
        // Switch content/mod lookups must stay case-insensitive like Windows/SD FAT (the smapi-internal
        // config.json template ships "UseCaseInsensitivePaths": null, which otherwise resolves false on Switch).
        settings.UseCaseInsensitivePaths = true;
#endif

        // apply
        this.Settings = settings;

        // update log manager if already initialized
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        this.LogManager?.ApplySettings(settings.ConsoleColorScheme, settings.ConsoleColorSchemes, settings.VerboseLogging, this.OverrideDeveloperMode ?? settings.DeveloperMode);
    }

    /// <summary>Read and deserialize a SMAPI JSON config file; on malformed/unreadable input move it to <c>*.corrupt-&lt;timestamp&gt;</c>, report it and return <see langword="null"/>.</summary>
    private T? TryReadConfigFile<T>(string path) where T : class
    {
        try
        {
            T? value = JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
            if (value is not null)
                return value;

            string? backup = TryQuarantineConfigFile(path);
            this.ReportConfigProblem($"Ignoring empty/null SMAPI config file '{path}'.{(backup != null ? $" The broken file was moved to '{backup}'." : "")} Using defaults.");
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            string? backup = TryQuarantineConfigFile(path);
            this.ReportConfigProblem($"Ignoring invalid SMAPI config file '{path}': {ex.Message}.{(backup != null ? $" The broken file was moved to '{backup}'." : "")} Using defaults.");
            return null;
        }
    }

    /// <summary>Populate a copy of <paramref name="settings"/> from a user override file; validate JSON syntax first, and quarantine + report malformed files instead of aborting launch or partially applying the override.</summary>
    /// <param name="path">The user override file path.</param>
    /// <param name="settings">The base settings to use when the override is absent, empty or invalid.</param>
    /// <param name="deserializerSettings">The JSON deserializer settings.</param>
    /// <returns>The settings with the override fully applied, or the unchanged base <paramref name="settings"/> when the override is invalid.</returns>
    private SConfig TryPopulateUserConfig(string path, SConfig settings, JsonSerializerSettings deserializerSettings)
    {
        try
        {
            string text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text))
                return settings;

            Newtonsoft.Json.Linq.JToken.Parse(text); // syntax check before touching the active settings

            // populate a clone first so a type mismatch on a later property cannot leave earlier properties applied
            SConfig candidate = JsonConvert.DeserializeObject<SConfig>(JsonConvert.SerializeObject(settings), deserializerSettings)
                ?? throw new InvalidOperationException("The base SMAPI settings couldn't be cloned.");
            JsonConvert.PopulateObject(text, candidate, deserializerSettings);
            return candidate;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            string? backup = TryQuarantineConfigFile(path);
            this.ReportConfigProblem($"Ignoring invalid SMAPI user config file '{path}': {ex.Message}.{(backup != null ? $" The broken file was moved to '{backup}'." : "")} Continuing with the base settings.");
            return settings;
        }
    }

    /// <summary>Move a broken config file aside as <c>&lt;path&gt;.corrupt-&lt;utc timestamp&gt;</c> so the game can start with defaults and the user can inspect it later.</summary>
    private static string? TryQuarantineConfigFile(string path)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            string backup = $"{path}.corrupt-{stamp}";
            int suffix = 1;
            while (File.Exists(backup))
                backup = $"{path}.corrupt-{stamp}-{suffix++}";
            File.Move(path, backup);
            return backup;
        }
        catch
        {
            try
            {
                string backup = $"{path}.corrupt-{stamp}";
                File.Copy(path, backup, overwrite: true);
                return backup;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Log a config fallback warning to the log file/host sink and queue a non-blocking toast.</summary>
    private void ReportConfigProblem(string message)
    {
        try
        {
            this.LogManager?.MonitorForGame.Log(message, LogLevel.Warn);
        }
        catch
        {
            // LogManager isn't initialized yet during the constructor; the host sink below still receives it
        }

        try
        {
#if SMAPI_NO_JIT
            PlatformHost.Current.LogSink?.Invoke("[smapi] " + message);
#else
            Console.Error.WriteLine("[smapi] " + message);
#endif
        }
        catch
        {
            // logging must never break startup
        }

        ErrorOverlayBridge.NotifyWarning("SMAPI config", message, 15_000);
    }

    /// <summary>Try to show a one-shot fatal error frame on the game's graphics device before SMAPI exits startup.</summary>
    private void TryShowFatalFrame(string title, Exception exception)
    {
        try
        {
            GraphicsDevice? device = null;
            try
            {
                device = this.Game?.GraphicsDevice;
            }
            catch
            {
                // device not created yet
            }

            if (device is null)
            {
                try
                {
                    device = Game1.graphics?.GraphicsDevice;
                }
                catch
                {
                    // device not created yet
                }
            }

            LoadingProgress.ShowFatal(device, title, exception.GetType().FullName + ": " + exception.Message);
        }
        catch
        {
            // showing a fatal frame is best-effort; the log still has the details
        }
    }

    /// <summary>Get the load/edit operations to apply to an asset by querying registered <see cref="IContentEvents.AssetRequested"/> event handlers.</summary>
    /// <param name="asset">The asset info being requested.</param>
    private AssetOperationGroup? RequestAssetOperations(IAssetInfo asset)
    {
        // get event
        var requestedEvent = this.EventManager.AssetRequested;
        if (!requestedEvent.HasListeners)
            return null;

        // raise event
        AssetRequestedEventArgs args = new(asset, this.GetOnBehalfOfContentPack);
        requestedEvent.Raise(
            invoke: (mod, invoke) =>
            {
                args.SetMod(mod);
                invoke(args);
            }
        );

        // collect operations
        return args.LoadOperations.Count != 0 || args.EditOperations.Count != 0
            ? new AssetOperationGroup(args.LoadOperations, args.EditOperations)
            : null;
    }

    /// <summary>Get the mod metadata for a content pack whose ID matches <paramref name="id"/>, if it's a valid content pack for the given <paramref name="mod"/>.</summary>
    /// <param name="mod">The mod requesting to act on the content pack's behalf.</param>
    /// <param name="id">The content pack ID.</param>
    /// <param name="verb">The verb phrase indicating what action will be performed, like 'load assets' or 'edit assets'.</param>
    /// <returns>Returns the content pack metadata if valid, else <c>null</c>.</returns>
    private IModMetadata? GetOnBehalfOfContentPack(IModMetadata mod, string? id, string verb)
    {
        if (id == null)
            return null;

        string errorPrefix = $"Can't {verb} on behalf of content pack ID '{id}'";

        // get target mod
        IModMetadata? onBehalfOf = this.ModRegistry.Get(id);
        if (onBehalfOf == null)
        {
            mod.LogAsModOnce($"{errorPrefix}: there's no content pack installed with that ID.", LogLevel.Warn);
            return null;
        }

        // make sure it's a content pack for the requesting mod
        if (!onBehalfOf.IsContentPack || !string.Equals(onBehalfOf.Manifest.ContentPackFor?.UniqueID, mod.Manifest.UniqueID, StringComparison.OrdinalIgnoreCase))
        {
            mod.LogAsModOnce($"{errorPrefix}: that isn't a content pack for this mod.", LogLevel.Warn);
            return null;
        }

        return onBehalfOf;
    }

    /// <summary>Raised immediately before the player returns to the title screen.</summary>
    private void OnReturningToTitle()
    {
        // perform cleanup
        this.Multiplayer.CleanupOnMultiplayerExit();
        this.ContentCore.OnReturningToTitleScreen();
        ErrorOverlayBridge.DismissAll(); // old error/warning toasts must not survive returning to title
    }

    /// <summary>Raised before the game exits.</summary>
    private void OnGameExiting()
    {
        this.Multiplayer.Disconnect(StardewValley.Multiplayer.DisconnectType.ClosedGame);
        this.Dispose(isError: false);
    }

    /// <summary>Raised when a mod network message is received.</summary>
    /// <param name="message">The message to deliver to applicable mods.</param>
    private void OnModMessageReceived(ModMessageModel message)
    {
        if (this.EventManager.ModMessageReceived.HasListeners)
        {
            // get mod IDs to notify
            HashSet<string> modIds = new(message.ToModIds ?? this.ModRegistry.GetAllIds(), StringComparer.OrdinalIgnoreCase);
            if (message.FromPlayerId == Game1.player?.UniqueMultiplayerID)
                modIds.Remove(message.FromModId); // don't send a broadcast back to the sender

            // raise events
            ModMessageReceivedEventArgs? args = null;
            this.EventManager.ModMessageReceived.Raise(
                invoke: (mod, invoke) =>
                {
                    if (modIds.Contains(mod.Manifest.UniqueID))
                    {
                        args ??= new(message, this.Toolkit.JsonHelper);
                        invoke(args);
                    }
                }
            );
        }
    }

    /// <summary>Constructor a content manager to read game content files.</summary>
    /// <param name="serviceProvider">The service provider to use to locate services.</param>
    /// <param name="rootDirectory">The root directory to search for content.</param>
    private LocalizedContentManager CreateContentManager(IServiceProvider serviceProvider, string rootDirectory)
    {
        // Game1._temporaryContent initializing from SGame constructor
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract -- this is the method that initializes it
        if (this.ContentCore == null)
        {
            this.ContentCore = new ContentCoordinator(
                serviceProvider: serviceProvider,
                rootDirectory: rootDirectory,
                currentCulture: Thread.CurrentThread.CurrentUICulture,
                monitor: this.Monitor,
                multiplayer: this.Multiplayer,
                reflection: this.Reflection,
                jsonHelper: this.Toolkit.JsonHelper,
                onLoadingFirstAsset: this.InitializeBeforeFirstAssetLoaded,
                onAssetLoaded: this.OnAssetLoaded,
                onAssetsInvalidated: this.OnAssetsInvalidated,
                getFileLookup: this.GetFileLookup,
                requestAssetOperations: this.RequestAssetOperations,
                hasAssetReadyListeners: () => this.EventManager.AssetReady.HasListeners
            );
            if (this.ContentCore.Language != this.Translator.LocaleEnum)
                this.Translator.SetLocale(this.ContentCore.GetLocale(), this.ContentCore.Language);

            this.NextContentManagerIsMain = true;
            return this.ContentCore.CreateGameContentManager("Game1._temporaryContent");
        }

        // Game1.content initializing from LoadContent
        if (this.NextContentManagerIsMain)
        {
            this.NextContentManagerIsMain = false;
            return this.ContentCore.MainContentManager;
        }

        // any other content manager
        return this.ContentCore.CreateGameContentManager("(generated)");
    }

    /// <summary>Get the current game instance. This may not be the main player if playing in split-screen.</summary>
    private SGame GetCurrentGameInstance()
    {
        return Game1.game1 as SGame
               ?? throw new InvalidOperationException("The current game instance wasn't created by SMAPI.");
    }

    /// <summary>Set the titles for the game and console windows.</summary>
    private void UpdateWindowTitles()
    {
        string consoleTitle = $"SMAPI {Constants.ApiVersion} - running Stardew Valley {Constants.GameVersion}";
        string gameTitle = $"Stardew Valley {Constants.GameVersion} - running SMAPI {Constants.ApiVersion}";

        string suffix = "";
        if (this.ModRegistry.AreAllModsLoaded)
            suffix += $" with {this.ModRegistry.GetAll().Count()} mods";
        if (Context.IsMultiplayer)
            suffix += $" [{(Context.IsMainPlayer ? "main player" : "farmhand")}]";

#if !SMAPI_NO_JIT
        this.Game.Window.Title = gameTitle + suffix;
#endif
        this.LogManager.SetConsoleTitle(consoleTitle + suffix);
    }

    /// <summary>Log a warning if software known to cause issues is installed.</summary>
    private void CheckForSoftwareConflicts()
    {
#if SMAPI_FOR_WINDOWS
        this.Monitor.Log("Checking for known software conflicts...");

        try
        {
            string[] registryKeys = [@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"];

            string[] installedNames = registryKeys
                .SelectMany(registryKey =>
                {
                    using RegistryKey? key = Registry.LocalMachine.OpenSubKey(registryKey);
                    if (key == null)
                        return Array.Empty<string>();

                    return key
                        .GetSubKeyNames()
                        .Select(subkeyName =>
                        {
                            using RegistryKey? subkey = key.OpenSubKey(subkeyName);
                            string? displayName = (string?)subkey?.GetValue("DisplayName");
                            string? displayVersion = (string?)subkey?.GetValue("DisplayVersion");

                            if (displayName != null && displayVersion != null && displayName.EndsWith($" {displayVersion}"))
                                displayName = displayName.Substring(0, displayName.Length - displayVersion.Length - 1);

                            return displayName;
                        })
                        .ToArray();
                })
                .Where(name => name != null && (name.Contains("MSI Afterburner") || name.Contains("RivaTuner")))
                .Select(name => name!)
                .Distinct()
                .OrderBy(name => name)
                .ToArray();

            if (installedNames.Any())
                this.Monitor.Log($"Found {string.Join(" and ", installedNames)} installed, which may conflict with SMAPI. If you experience errors or crashes, try disabling that software or adding an exception for SMAPI and Stardew Valley.", LogLevel.Warn);
            else
                this.Monitor.Log("   None found!");
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Failed when checking for conflicting software. Technical details:\n{ex}");
        }
#endif
    }

    /// <summary>Asynchronously check for a new version of SMAPI, installed mods, or the 'malicious mods' blacklist.</summary>
    /// <param name="mods">The mods to include in update checks (if eligible).</param>
    private async Task CheckForUpdatesAsync(IModMetadata[] mods)
    {
        //
        // Note: all asynchronous HTTP calls are deliberately done in the same background thread to
        // avoid AccessViolationException crashes for players with ReShade installed. See
        // discussion: https://discord.com/channels/137344473976799233/1394409970153427157
        //

        if (this.Settings.CheckForUpdates)
        {
            try
            {
                // create client
                using WebApiClient client = new(this.Settings.WebApiBaseUrl, Constants.ApiVersion);
                this.Monitor.Log("Checking for updates...");

                // check SMAPI version
                {
                    ISemanticVersion? updateFound = null;
                    string? updateUrl = null;
                    try
                    {
                        // fetch update check
                        IDictionary<string, ModEntryModel> response = await client.GetModInfoAsync(
                            mods: [new ModSearchEntryModel("Pathoschild.SMAPI", Constants.ApiVersion, [$"GitHub:{this.Settings.GitHubProjectName}"])],
                            apiVersion: Constants.ApiVersion,
                            gameVersion: Constants.GameVersion,
                            platform: Constants.Platform
                        );
                        ModEntryModel updateInfo = response.Single().Value;
                        updateFound = updateInfo.SuggestedUpdate?.Version;
                        updateUrl = updateInfo.SuggestedUpdate?.Url;

                        // log message
                        if (updateFound != null)
                            this.Monitor.Log($"You can update SMAPI to {updateFound}: {updateUrl}", LogLevel.Alert);
                        else
                            this.Monitor.Log("   SMAPI okay.");

                        // show errors
                        if (updateInfo.Errors.Any())
                        {
                            this.Monitor.Log("Couldn't check for a new version of SMAPI. This won't affect your game, but you may not be notified of new versions if this keeps happening.", LogLevel.Warn);
                            this.Monitor.Log($"Error: {string.Join("\n", updateInfo.Errors)}");
                        }
                    }
                    catch (Exception ex)
                    {
                        this.Monitor.Log("Couldn't check for a new version of SMAPI. This won't affect your game, but you won't be notified of new versions if this keeps happening.", LogLevel.Warn);
                        this.Monitor.Log(ex is WebException && ex.InnerException == null
                            ? $"Error: {ex.Message}"
                            : $"Error: {ex.GetLogSummary()}"
                        );
                    }

                    // show update message on next launch
                    if (updateFound != null)
                        this.LogManager.WriteUpdateMarker(updateFound.ToString(), updateUrl ?? Constants.HomePageUrl);
                }

                // check mod versions
                if (mods.Any())
                {
                    try
                    {
                        HashSet<string> suppressUpdateChecks = this.Settings.SuppressUpdateChecks;

                        // prepare search model
                        List<ModSearchEntryModel> searchMods = [];
                        foreach (IModMetadata mod in mods)
                        {
                            if (!mod.HasId() || suppressUpdateChecks.Contains(mod.Manifest.UniqueID))
                                continue;

                            string[] updateKeys = mod
                                .GetUpdateKeys(validOnly: true)
                                .Select(p => p.ToString())
                                .ToArray();
                            searchMods.Add(new ModSearchEntryModel(mod.Manifest.UniqueID, mod.Manifest.Version, updateKeys.ToArray(), isBroken: mod.Status == ModMetadataStatus.Failed));
                        }

                        // fetch results
                        this.Monitor.Log($"   Checking for updates to {searchMods.Count} mods...");
                        IDictionary<string, ModEntryModel> results = await client.GetModInfoAsync(searchMods.ToArray(), apiVersion: Constants.ApiVersion, gameVersion: Constants.GameVersion, platform: Constants.Platform);

                        // extract update alerts & errors
                        var updates = new List<Tuple<IModMetadata, ISemanticVersion, string>>();
                        var errors = new StringBuilder();
                        foreach (IModMetadata mod in mods.OrderBy(p => p.DisplayName))
                        {
                            // link to update-check data
                            if (!mod.HasId() || !results.TryGetValue(mod.Manifest.UniqueID, out ModEntryModel? result))
                                continue;
                            mod.SetUpdateData(result);

                            // handle errors
                            if (result.Errors.Any())
                            {
                                errors.AppendLine(result.Errors.Length == 1
                                    ? $"   {mod.DisplayName}: {result.Errors[0]}"
                                    : $"   {mod.DisplayName}:\n      - {string.Join("\n      - ", result.Errors)}"
                                );
                            }

                            // handle update
                            if (result.SuggestedUpdate != null)
                                updates.Add(Tuple.Create(mod, result.SuggestedUpdate.Version, result.SuggestedUpdate.Url));
                        }

                        // show update errors
                        if (errors.Length != 0)
                            this.Monitor.Log("Got update-check errors for some mods:\n" + errors.ToString().TrimEnd());

                        // show update alerts
                        if (updates.Any())
                        {
                            this.Monitor.Newline();
                            this.Monitor.Log($"You can update {updates.Count} mod{(updates.Count != 1 ? "s" : "")}:", LogLevel.Alert);
                            foreach ((IModMetadata mod, ISemanticVersion newVersion, string newUrl) in updates)
                                this.Monitor.Log($"   {mod.DisplayName} {newVersion}: {newUrl} (you have {mod.Manifest.Version})", LogLevel.Alert);
                        }
                        else
                            this.Monitor.Log("   All mods up to date.");
                    }
                    catch (Exception ex)
                    {
                        this.Monitor.Log("Couldn't check for new mod versions. This won't affect your game, but you won't be notified of mod updates if this keeps happening.", LogLevel.Warn);
                        this.Monitor.Log(ex is WebException && ex.InnerException == null
                            ? ex.Message
                            : ex.ToString()
                        );
                    }
                }
            }
            catch (Exception ex)
            {
                this.Monitor.Log("Couldn't check for updates. This won't affect your game, but you won't be notified of SMAPI or mod updates if this keeps happening.", LogLevel.Warn);
                this.Monitor.Log(ex is WebException && ex.InnerException == null
                    ? ex.Message
                    : ex.ToString()
                );
            }
        }

        if (this.Settings.CheckForBlacklistUpdates)
        {
            try
            {
                // get MD5 hash on the server
                using IClient client = new FluentClient();
                string serverHash;
                {
                    IResponse response = await client.SendAsync(HttpMethod.Head, this.Settings.BlacklistUrl);
                    byte[] hashBytes =
                        response.Message.Content.Headers.ContentMD5
                        ?? throw new InvalidOperationException("Can't fetch Content-MD5 header from the web server.");

                    serverHash = FileUtilities.GetHashString(hashBytes);
                }

                // skip if up-to-date
                string localHash = FileUtilities.GetFileHash(Constants.ApiBlacklistActualPath!);
                if (localHash == serverHash)
                {
                    this.Monitor.Log("   Mod blacklist OK.");
                    return;
                }

                // fetch new file
                IResponse newData = await client.GetAsync(this.Settings.BlacklistUrl);
                ModBlacklistModel? newModel = await newData.As<ModBlacklistModel?>();
                if (newModel?.Blacklist.Length is not >= 0)
                    throw new InvalidOperationException("Can't deserialize mod blacklist from the web server, skipping update.");

                // save new file
                await using (Stream downloadStream = await newData.AsStream())
                await using (FileStream stream = File.OpenWrite(Constants.ApiBlacklistFetchedPath))
                    await downloadStream.CopyToAsync(stream);

                this.Monitor.Log($"   Mod blacklist updated to match the server (updated from {localHash} to {serverHash}). The changes will take effect on the next SMAPI launch.");
            }
            catch (Exception ex)
            {
                this.Monitor.Log("Couldn't check for updates to the mod blacklist. This won't affect your game, but SMAPI may not block new malicious mods.", LogLevel.Warn);
                this.Monitor.Log(ex is WebException && ex.InnerException == null
                    ? ex.Message
                    : ex.ToString()
                );
            }
        }
    }

    /// <summary>Verify the game's content files and log a warning if any are missing or modified.</summary>
    public void LogContentIntegrityIssues()
    {
        if (!this.Settings.CheckContentIntegrity)
        {
            this.Monitor.Log("You disabled content integrity checks, so you won't be notified if a game content file is missing or corrupted.", LogLevel.Warn);
            return;
        }

        string contentPath = Constants.ContentPath;

        // get file
        FileInfo hashesFile = new(Path.Combine(contentPath, "ContentHashes.json"));
        if (!hashesFile.Exists)
        {
            this.Monitor.Log($"The game's '{hashesFile.Name}' content file doesn't exist, so SMAPI can't check if the game's content files are valid.", LogLevel.Warn);
            return;
        }

        // load hashes
        Dictionary<string, string> hashes;
        try
        {
            var data = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(hashesFile.FullName));
            if (data?.Count is not > 0)
            {
                this.Monitor.Log($"The game's '{hashesFile.Name}' content file could not be loaded, so SMAPI can't check if the game's content files are valid.", LogLevel.Error);
                return;
            }

            hashes = new Dictionary<string, string>(data, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"The game's '{hashesFile.Name}' content file could not be loaded, so SMAPI can't check if the game's content files are valid.\nTechnical details: {ex.GetLogSummary()}", LogLevel.Error);
            return;
        }

        // validate all content files
        List<string>? modifiedFiles = null;
        using (MD5 md5 = MD5.Create())
        {
            foreach (string assetPath in Directory.GetFiles(contentPath, "*", SearchOption.AllDirectories))
            {
                string relativePath = PathUtilities.NormalizeAssetName(Path.GetRelativePath(contentPath, assetPath));

                if (hashes.TryGetValue(relativePath, out string? expectedHash))
                {
                    string hash = FileUtilities.GetFileHash(md5, assetPath);
                    if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        modifiedFiles ??= [];
                        modifiedFiles.Add(relativePath);
                    }

                    hashes.Remove(relativePath);
                }
            }
        }

        // log missing files
        if (hashes.Count > 0)
        {
            modifiedFiles ??= [];

            foreach (string remainingFile in hashes.Keys)
                modifiedFiles.Add($"{remainingFile} (missing)");
        }

        // log modified files
        if (modifiedFiles != null)
        {
            this.Monitor.Log(
                $"""
                 Some of the game's content files were modified or corrupted. This may cause game crashes, errors, or other issues.
                 See https://smapi.io/reset-content for help fixing this.

                 Affected assets:
                    - {string.Join("\n   - ", modifiedFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))}
                 """,
                LogLevel.Warn
            );
        }
    }

    /// <summary>Create a directory path if it doesn't exist.</summary>
    /// <param name="path">The directory path.</param>
    private void VerifyPath(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            // note: this happens before this.Monitor is initialized
#if SMAPI_NO_JIT
            PlatformHost.Current.LogSink?.Invoke($"Couldn't create a path: {path}\n\n{ex.GetLogSummary()}");
#else
            Console.WriteLine($"Couldn't create a path: {path}\n\n{ex.GetLogSummary()}");
#endif
        }
    }

    /// <summary>Load and hook up the given mods.</summary>
    /// <param name="mods">The mods to load.</param>
    /// <param name="jsonHelper">The JSON helper with which to read mods' JSON files.</param>
    /// <param name="contentCore">The content manager to use for mod content.</param>
    /// <param name="modDatabase">Handles access to SMAPI's internal mod metadata list.</param>
    private void LoadMods(IModMetadata[] mods, JsonHelper jsonHelper, ContentCoordinator contentCore, ModDatabase modDatabase)
    {
        this.Monitor.Log("Loading mods...", LogLevel.Debug);

        // load mods
        IList<IModMetadata> skippedMods = new List<IModMetadata>();
        HashSet<string> suppressUpdateChecks = this.Settings.SuppressUpdateChecks;
#if SMAPI_NO_JIT
        IInterfaceProxyFactory noJitProxyFactory = new NoJitInterfaceProxyFactory(this.Monitor);
        for (int i = 0; i < mods.Length; i++)
        {
            IModMetadata mod = mods[i];
            LoadingProgress.Progress("LOADING MODS", i + 1, mods.Length, 0.02, 0.24);
            bool modLoaded;
            ModFailReason? failReason = null;
            string? errorPhrase = null;
            string? errorDetails = null;
            try
            {
                modLoaded = this.TryLoadMod(mod, mods, assemblyLoader: null, noJitProxyFactory, jsonHelper, contentCore, modDatabase, suppressUpdateChecks, out failReason, out errorPhrase, out errorDetails);
            }
            catch (Exception ex)
            {
                // A missing SD mod data folder / unexpected mod-load failure must skip that mod, not abort startup.
                modLoaded = false;
                failReason = ModFailReason.LoadFailed;
                errorPhrase = "an unexpected error occurred while loading it";
                errorDetails = $"Error: {ex.GetLogSummary()}";
                this.Monitor.Log($"Failed loading mod '{mod.DisplayName}': {ex.GetLogSummary()}", LogLevel.Error);
            }

            if (!modLoaded)
            {
                mod.SetStatus(ModMetadataStatus.Failed, failReason ?? ModFailReason.LoadFailed, errorPhrase, errorDetails);
                skippedMods.Add(mod);
            }
        }
#else
        using (AssemblyLoader modAssemblyLoader = new(Constants.Platform, this.Monitor, this.Settings.ParanoidWarnings, this.Settings.RewriteMods, this.Settings.LogTechnicalDetailsForBrokenMods))
        {
            // init
            IInterfaceProxyFactory proxyFactory = new InterfaceProxyFactory();

            // load mods
            foreach (IModMetadata mod in mods)
            {
                bool modLoaded;
                ModFailReason? failReason = null;
                string? errorPhrase = null;
                string? errorDetails = null;
                try
                {
                    modLoaded = this.TryLoadMod(mod, mods, modAssemblyLoader, proxyFactory, jsonHelper, contentCore, modDatabase, suppressUpdateChecks, out failReason, out errorPhrase, out errorDetails);
                }
                catch (Exception ex)
                {
                    modLoaded = false;
                    failReason = ModFailReason.LoadFailed;
                    errorPhrase = "an unexpected error occurred while loading it";
                    errorDetails = $"Error: {ex.GetLogSummary()}";
                    this.Monitor.Log($"Failed loading mod '{mod.DisplayName}': {ex.GetLogSummary()}", LogLevel.Error);
                }

                if (!modLoaded)
                {
                    mod.SetStatus(ModMetadataStatus.Failed, failReason ?? ModFailReason.LoadFailed, errorPhrase, errorDetails);
                    skippedMods.Add(mod);
                }
            }
        }
#endif

        IModMetadata[] loaded = this.ModRegistry.GetAll().ToArray();
        IModMetadata[] loadedContentPacks = loaded.Where(p => p.IsContentPack).ToArray();
        IModMetadata[] loadedMods = loaded.Where(p => !p.IsContentPack).ToArray();

        // unlock content packs
        this.ModRegistry.AreAllModsLoaded = true;

        // log mod info (the skipped-mods summary toast is emitted once by LogManager.LogModWarnings)
        this.LogManager.LogModInfo(loaded, loadedContentPacks, loadedMods, skippedMods.ToArray(), this.Settings.ParanoidWarnings, this.Settings.LogTechnicalDetailsForBrokenMods, this.Settings.FixHarmony);

        // initialize translations
        LoadingProgress.Stage("LOADING STARDEW VALLEY", "PREPARING MODS AND TRANSLATIONS");
        this.ReloadTranslations(loaded);

        // initialize loaded non-content-pack mods
        this.Monitor.Log("Launching mods...", LogLevel.Debug);
        for (int launchIndex = 0; launchIndex < loadedMods.Length; launchIndex++)
        {
            IModMetadata metadata = loadedMods[launchIndex];
            LoadingProgress.Progress("STARTING MODS", launchIndex + 1, loadedMods.Length, 0.24, 0.50);
            IMod mod =
                metadata.Mod
                ?? throw new InvalidOperationException($"The '{metadata.DisplayName}' mod is not initialized correctly."); // should never happen, but avoids nullability warnings

            // initialize mod
            Context.HeuristicModsRunningCode.Push(metadata);
            {
                // call entry method
                try
                {
                    mod.Entry(mod.Helper);
                }
                catch (Exception ex)
                {
                    metadata.LogAsModWithoutToast($"Mod crashed on entry and might not work correctly. Technical details:\n{ex.GetLogSummary()}", LogLevel.Error);
                    ErrorOverlayBridge.Notify("Mod crashed: " + metadata.DisplayName, "Crashed on entry - see the SMAPI log", isError: true, 15_000);
                }

                // get mod API
                try
                {
                    object? api = mod.GetApi();
                    if (api != null && !api.GetType().IsPublic)
                    {
                        api = null;
                        this.Monitor.Log($"{metadata.DisplayName} provides an API instance with a non-public type. This isn't currently supported, so the API won't be available to other mods.", LogLevel.Warn);
                    }

                    if (api != null)
                        this.Monitor.Log($"   Found mod-provided API ({api.GetType().FullName}).");
                    metadata.SetApi(api);
                }
                catch (Exception ex)
                {
                    this.Monitor.Log($"Failed loading mod-provided API for {metadata.DisplayName}. Integrations with other mods may not work. Error: {ex.GetLogSummary()}", LogLevel.Error);
                }

                // validate mod doesn't implement both GetApi() and GetApi(mod)
                if (metadata.Api != null && mod.GetType().GetMethod(nameof(Mod.GetApi), [typeof(IModInfo)])!.DeclaringType != typeof(Mod))
                    metadata.LogAsMod($"Mod implements both {nameof(Mod.GetApi)}() and {nameof(Mod.GetApi)}({nameof(IModInfo)}), which isn't allowed. The latter will be ignored.", LogLevel.Error);
            }
            Context.HeuristicModsRunningCode.TryPop(out _);
        }

        // unlock mod integrations
        this.ModRegistry.AreAllModsInitialized = true;

        LoadingProgress.Stage("LOADING STARDEW VALLEY", "LOADING GAME CONTENT AND MOD ASSETS");
        this.Monitor.Log("Mods loaded and ready!", LogLevel.Debug);
    }

    /// <summary>Load a given mod.</summary>
    /// <param name="mod">The mod to load.</param>
    /// <param name="mods">The mods being loaded.</param>
    /// <param name="assemblyLoader">Preprocesses and loads mod assemblies, or <c>null</c> in no-JIT builds where mods come from the baked mod catalog.</param>
    /// <param name="proxyFactory">Generates proxy classes to access mod APIs through an arbitrary interface.</param>
    /// <param name="jsonHelper">The JSON helper with which to read mods' JSON files.</param>
    /// <param name="contentCore">The content manager to use for mod content.</param>
    /// <param name="modDatabase">Handles access to SMAPI's internal mod metadata list.</param>
    /// <param name="suppressUpdateChecks">The mod IDs to ignore when validating update keys.</param>
    /// <param name="failReason">The reason the mod couldn't be loaded, if applicable.</param>
    /// <param name="errorReasonPhrase">The user-facing reason phrase explaining why the mod couldn't be loaded (if applicable).</param>
    /// <param name="errorDetails">More detailed info about the error intended for developers (if any).</param>
    /// <returns>Returns whether the mod was successfully loaded.</returns>
    private bool TryLoadMod(IModMetadata mod, IModMetadata[] mods, AssemblyLoader? assemblyLoader, IInterfaceProxyFactory proxyFactory, JsonHelper jsonHelper, ContentCoordinator contentCore, ModDatabase modDatabase, HashSet<string> suppressUpdateChecks, [NotNullWhen(false)] out ModFailReason? failReason, out string? errorReasonPhrase, out string? errorDetails)
    {
        errorDetails = null;

        // a baked mod whose SD data folder is missing (e.g. --no-mod-data build) must be skipped, not crash startup with DirectoryNotFoundException
        if (!Directory.Exists(mod.DirectoryPath))
        {
            string message = $"   Skipping mod '{mod.DisplayName}': its data folder '{mod.DirectoryPath}' is missing on the SD card.";
            try
            {
                this.Monitor.Log(message, LogLevel.Warn);
            }
            catch
            {
                // logging a skipped mod must never abort mod loading
            }

            failReason = ModFailReason.LoadFailed;
            errorReasonPhrase = "its mod folder is missing on the SD card";
            errorDetails = null;
            return false;
        }

        // get basic shared info
        IFileLookup fileLookup;
        try
        {
            fileLookup = this.GetFileLookup(mod.DirectoryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException or ArgumentException or NotSupportedException)
        {
            this.Monitor.Log($"   Skipping mod '{mod.DisplayName}': couldn't scan its folder '{mod.DirectoryPath}': {ex.Message}", LogLevel.Warn);
            failReason = ModFailReason.LoadFailed;
            errorReasonPhrase = "its mod folder couldn't be read";
            errorDetails = $"Error: {ex.GetLogSummary()}";
            return false;
        }

        IManifest? manifest = mod.Manifest;
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract -- mod may be invalid at this point
        FileInfo? assemblyFile = null;
        if (manifest?.EntryDll != null)
        {
            try
            {
                assemblyFile = fileLookup.GetFile(manifest.EntryDll);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException or ArgumentException or NotSupportedException)
            {
                this.Monitor.Log($"   Skipping mod '{mod.DisplayName}': couldn't look up '{manifest.EntryDll}' in '{mod.DirectoryPath}': {ex.Message}", LogLevel.Warn);
                failReason = ModFailReason.LoadFailed;
                errorReasonPhrase = "its DLL couldn't be found in the mod folder";
                errorDetails = $"Error: {ex.GetLogSummary()}";
                return false;
            }
        }

        // log entry
        {
            string relativePath = mod.GetRelativePathWithRoot();

            if (mod.IsContentPack)
                this.Monitor.Log($"   {mod.DisplayName} (from {relativePath}, ID: {manifest?.UniqueID}) [content pack]...");
            else if (manifest?.EntryDll != null)
            {
#if SMAPI_NO_JIT
                string? assemblyVersion = this.ModCatalog?.GetEntry(manifest.UniqueID)?.ModType?.Assembly.GetName().Version?.ToString();
#else
                this.TryGetAssemblyVersion(assemblyFile?.FullName, out string? assemblyVersion);
#endif
                this.Monitor.Log($"   {mod.DisplayName} (from {relativePath}{Path.DirectorySeparatorChar}{manifest.EntryDll}, ID: {manifest.UniqueID}, assembly version: {assemblyVersion ?? "<unknown>"})..."); // don't use Path.Combine here, since EntryDLL might not be valid
            }
            else
                this.Monitor.Log($"   {mod.DisplayName} (from {relativePath}, ID: {manifest?.UniqueID ?? "<unknown>"})...");
        }

        // add warning for missing update key
        if (mod.HasId() && !suppressUpdateChecks.Contains(manifest!.UniqueID) && !mod.HasValidUpdateKeys())
            mod.SetWarning(ModWarning.NoUpdateKeys);

        // validate status
        if (mod.Status == ModMetadataStatus.Failed)
        {
            this.Monitor.Log($"      Failed: {mod.ErrorDetails ?? mod.Error}");
            failReason = mod.FailReason ?? ModFailReason.LoadFailed;
            errorReasonPhrase = mod.Error;
            return false;
        }

        // validate dependencies
        // Although dependencies are validated before mods are loaded, a dependency may have failed to load.
        foreach (IManifestDependency dependency in manifest!.Dependencies.Where(p => p.IsRequired))
        {
            // not missing
            if (this.ModRegistry.Get(dependency.UniqueID) != null)
                continue;

            // ignored in compatibility list (e.g. fully replaced by the game code)
            if (modDatabase.Get(dependency.UniqueID)?.IgnoreDependencies is true)
                continue;

            // mark failed
            string dependencyName = mods
                .FirstOrDefault(otherMod => otherMod.HasId(dependency.UniqueID))
                ?.DisplayName ?? dependency.UniqueID;
            errorReasonPhrase = $"it needs the '{dependencyName}' mod, which couldn't be loaded.";
            failReason = ModFailReason.MissingDependencies;
            return false;
        }

        // load as content pack
        if (mod.IsContentPack)
        {
            // The parent mod may have failed earlier in TryLoadMod (missing folder, invalid entry, ...);
            // a content pack whose parent isn't loaded must be skipped instead of left registered.
            string? parentId = manifest.ContentPackFor?.UniqueID;
            if (string.IsNullOrWhiteSpace(parentId) || this.ModRegistry.Get(parentId) == null)
            {
                string parentName = parentId is not null
                    ? mods.FirstOrDefault(otherMod => otherMod.HasId(parentId))?.DisplayName ?? parentId
                    : "unknown";
                errorReasonPhrase = $"it needs the '{parentName}' mod, which couldn't be loaded.";
                failReason = ModFailReason.MissingDependencies;
                return false;
            }

            IMonitor monitor = this.LogManager.GetMonitor(manifest.UniqueID, mod.DisplayName);
            GameContentHelper gameContentHelper = new(this.ContentCore, mod, mod.DisplayName, monitor, this.Reflection);
            IModContentHelper modContentHelper = new ModContentHelper(this.ContentCore, mod.DirectoryPath, mod, mod.DisplayName, gameContentHelper.GetUnderlyingContentManager(), this.Reflection);
            TranslationHelper translationHelper = new(mod, contentCore.GetLocale(), contentCore.Language);
            IContentPack contentPack = new ContentPack(mod.DirectoryPath, manifest, modContentHelper, translationHelper, jsonHelper, fileLookup);
            mod.SetMod(contentPack, monitor, translationHelper);
            this.ModRegistry.Add(mod);

            errorReasonPhrase = null;
            failReason = null;
            return true;
        }

        // load as mod
        else
        {
            // load mod
#if SMAPI_NO_JIT
            BakedModEntry? bakedEntry = this.ModCatalog?.GetEntry(manifest.UniqueID);
            if (bakedEntry?.ModType is null)
            {
                errorReasonPhrase = "it isn't included in the baked mod catalog for this no-JIT build.";
                errorDetails = $"No baked entry with an AOT-compiled '{nameof(Mod)}' type was found for mod ID '{manifest.UniqueID}'.";
                failReason = ModFailReason.LoadFailed;
                return false;
            }

            Assembly modAssembly = bakedEntry.ModType.Assembly;
            this.ModRegistry.TrackAssemblies(mod, modAssembly);
#else
            Assembly modAssembly;
            try
            {
                modAssembly = assemblyLoader!.Load(mod, assemblyFile!, assumeCompatible: mod.DataRecord?.Status == ModStatus.AssumeCompatible);
                this.ModRegistry.TrackAssemblies(mod, modAssembly);
            }
            catch (IncompatibleInstructionException) // details already in trace logs
            {
                string[] updateUrls = new[] { modDatabase.GetModPageUrlFor(manifest.UniqueID), "https://smapi.io/mods" }.Where(p => p != null).ToArray()!;
                errorReasonPhrase = $"it's no longer compatible. Please check for a new version at {string.Join(" or ", updateUrls)}";
                failReason = ModFailReason.Incompatible;
                return false;
            }
            catch (SAssemblyLoadFailedException ex)
            {
                errorReasonPhrase = $"its DLL couldn't be loaded: {ex.Message}";
                failReason = ModFailReason.LoadFailed;
                return false;
            }
            catch (Exception ex)
            {
                errorReasonPhrase = "its DLL couldn't be loaded.";
                if (ex is BadImageFormatException && !EnvironmentUtility.Is64BitAssembly(assemblyFile!.FullName))
                    errorReasonPhrase = "it needs to be updated for 64-bit mode.";

                errorDetails = $"Error: {ex.GetLogSummary()}";
                failReason = ModFailReason.LoadFailed;
                return false;
            }
#endif

            // initialize mod
            try
            {
                // get mod instance
                if (!this.TryLoadModEntry(mod, modAssembly, out Mod? modEntry, out errorReasonPhrase))
                {
                    failReason = ModFailReason.LoadFailed;
                    return false;
                }

                // get content packs
                IContentPack[] GetContentPacks()
                {
                    if (!this.ModRegistry.AreAllModsLoaded)
                        throw new InvalidOperationException("Can't access content packs before SMAPI finishes loading mods.");

                    return this.ModRegistry
                        .GetAll(assemblyMods: false)
                        .Where(p => p.IsContentPack && mod.HasId(p.Manifest.ContentPackFor!.UniqueID))
                        .Select(p => p.ContentPack!)
                        .ToArray();
                }

                // init mod helpers
                IMonitor monitor = this.LogManager.GetMonitor(manifest.UniqueID, mod.DisplayName);
                TranslationHelper translationHelper = new(mod, contentCore.GetLocale(), contentCore.Language);
                IModHelper modHelper;
                {
                    IModEvents events = new ModEvents(mod, this.EventManager);
                    ICommandHelper commandHelper = new CommandHelper(mod, this.CommandManager);
                    GameContentHelper gameContentHelper = new(contentCore, mod, mod.DisplayName, monitor, this.Reflection);
                    IModContentHelper modContentHelper = new ModContentHelper(contentCore, mod.DirectoryPath, mod, mod.DisplayName, gameContentHelper.GetUnderlyingContentManager(), this.Reflection);
                    IContentPackHelper contentPackHelper = new ContentPackHelper(
                        mod: mod,
                        contentPacks: new Lazy<IContentPack[]>(GetContentPacks),
                        createContentPack: (dirPath, fakeManifest) => this.CreateFakeContentPack(dirPath, fakeManifest, contentCore, mod)
                    );
                    IDataHelper dataHelper = new DataHelper(mod, mod.DirectoryPath, jsonHelper);
                    IReflectionHelper reflectionHelper = new ReflectionHelper(mod, mod.DisplayName, this.Reflection);
                    IModRegistry modRegistryHelper = new ModRegistryHelper(mod, this.ModRegistry, proxyFactory, monitor);
                    IMultiplayerHelper multiplayerHelper = new MultiplayerHelper(mod, this.Multiplayer);

                    modHelper = new ModHelper(mod, mod.DirectoryPath, () => this.GetCurrentGameInstance().Input, events, gameContentHelper, modContentHelper, contentPackHelper, commandHelper, dataHelper, modRegistryHelper, reflectionHelper, multiplayerHelper, translationHelper);
                }

                // init mod
                modEntry.ModManifest = manifest;
                modEntry.Helper = modHelper;
                modEntry.Monitor = monitor;

                // track mod
                mod.SetMod(modEntry, translationHelper);
                this.ModRegistry.Add(mod);
                failReason = null;
                return true;
            }
            catch (Exception ex)
            {
                errorReasonPhrase = $"initialization failed:\n{ex.GetLogSummary()}";
                failReason = ModFailReason.LoadFailed;
                return false;
            }
        }
    }

    /// <summary>Get the display version for an assembly file, if it's valid.</summary>
    /// <param name="filePath">The absolute path to the assembly file.</param>
    /// <param name="versionString">The extracted display version, if valid.</param>
    /// <returns>Returns whether the assembly version was successfully extracted.</returns>
    private bool TryGetAssemblyVersion(string? filePath, [NotNullWhen(true)] out string? versionString)
    {
        if (filePath is null || !File.Exists(filePath))
        {
            versionString = null;
            return false;
        }

        try
        {
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(filePath);
            versionString = version.FilePrivatePart == 0
                ? $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}"
                : $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}.{version.FilePrivatePart}";
            return true;
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Error extracting assembly version from '{filePath}': {ex.GetLogSummary()}");
            versionString = null;
            return false;
        }
    }

    /// <summary>Create a fake content pack instance for a parent mod.</summary>
    /// <param name="packDirPath">The absolute path to the fake content pack's directory.</param>
    /// <param name="packManifest">The fake content pack's manifest.</param>
    /// <param name="contentCore">The content manager to use for mod content.</param>
    /// <param name="parentMod">The mod for which the content pack is being created.</param>
    private IContentPack CreateFakeContentPack(string packDirPath, IManifest packManifest, ContentCoordinator contentCore, IModMetadata parentMod)
    {
        // create fake mod info
        string relativePath = Path.GetRelativePath(Constants.ModsPath, packDirPath);
        IModMetadata fakeMod = new ModMetadata(
            displayName: packManifest.Name,
            directoryPath: packDirPath,
            rootPath: Constants.ModsPath,
            manifest: packManifest,
            dataRecord: null,
            isIgnored: false
        );

        // create mod helpers
        IMonitor packMonitor = this.LogManager.GetMonitor(packManifest.UniqueID, packManifest.Name);
        GameContentHelper gameContentHelper = new(contentCore, fakeMod, packManifest.Name, packMonitor, this.Reflection);
        IModContentHelper packContentHelper = new ModContentHelper(contentCore, packDirPath, fakeMod, packManifest.Name, gameContentHelper.GetUnderlyingContentManager(), this.Reflection);
        TranslationHelper packTranslationHelper = new(fakeMod, contentCore.GetLocale(), contentCore.Language);

        // add content pack
        IFileLookup fileLookup = this.GetFileLookup(packDirPath);
        ContentPack contentPack = new(packDirPath, packManifest, packContentHelper, packTranslationHelper, this.Toolkit.JsonHelper, fileLookup);
        this.ReloadTranslationsForTemporaryContentPack(parentMod, contentPack);
        parentMod.FakeContentPacks.Add(new WeakReference<ContentPack>(contentPack));

        // log change
        string pathLabel = packDirPath.Contains("..") ? packDirPath : relativePath;
        this.Monitor.Log($"{parentMod.DisplayName} created dynamic content pack '{packManifest.Name}' (unique ID: {packManifest.UniqueID}{(packManifest.Name.Contains(pathLabel) ? "" : $", path: {pathLabel}")}).");

        return contentPack;
    }

    /// <summary>Load a mod's entry class.</summary>
    /// <param name="metadata">The mod metadata whose entry class is being loaded.</param>
    /// <param name="modAssembly">The mod assembly.</param>
    /// <param name="mod">The loaded instance.</param>
    /// <param name="error">The error indicating why loading failed (if applicable).</param>
    /// <returns>Returns whether the mod entry class was successfully loaded.</returns>
    private bool TryLoadModEntry(IModMetadata metadata, Assembly modAssembly, [NotNullWhen(true)] out Mod? mod, [NotNullWhen(false)] out string? error)
    {
        mod = null;
#if SMAPI_NO_JIT
        // use the AOT-compiled entry type from the baked catalog instead of scanning the assembly
        Type? modType = metadata.HasId() ? this.ModCatalog?.GetEntry(metadata.Manifest.UniqueID)?.ModType : null;
        if (modType is null)
        {
            error = $"its entry class isn't included in the baked mod catalog.";
            return false;
        }
        if (!typeof(Mod).IsAssignableFrom(modType) || modType.IsAbstract)
        {
            error = $"its baked entry type '{modType.FullName}' isn't a concrete '{nameof(Mod)}' subclass.";
            return false;
        }

        // get implementation
        Context.HeuristicModsRunningCode.Push(metadata);
        try
        {
            mod = (Mod?)Activator.CreateInstance(modType);
        }
        finally
        {
            Context.HeuristicModsRunningCode.TryPop(out _);
        }

        if (mod == null)
        {
            error = "its entry class couldn't be instantiated.";
            return false;
        }

        error = null;
        return true;
#else
        // find type
        TypeInfo[] modEntries = modAssembly.DefinedTypes.Where(type => typeof(Mod).IsAssignableFrom(type) && !type.IsAbstract).Take(2).ToArray();
        if (modEntries.Length == 0)
        {
            error = $"its DLL has no '{nameof(Mod)}' subclass.";
            return false;
        }
        if (modEntries.Length > 1)
        {
            error = $"its DLL contains multiple '{nameof(Mod)}' subclasses.";
            return false;
        }

        // get implementation
        Context.HeuristicModsRunningCode.Push(metadata);
        try
        {
            mod = (Mod?)modAssembly.CreateInstance(modEntries[0].ToString());
        }
        finally
        {
            Context.HeuristicModsRunningCode.TryPop(out _);
        }

        if (mod == null)
        {
            error = "its entry class couldn't be instantiated.";
            return false;
        }

        error = null;
        return true;
#endif
    }

    /// <summary>Reload translations for all mods.</summary>
    private void ReloadTranslations()
    {
        this.ReloadTranslations(this.ModRegistry.GetAll());
    }

    /// <summary>Reload translations for the given mods.</summary>
    /// <param name="mods">The mods for which to reload translations.</param>
    private void ReloadTranslations(IEnumerable<IModMetadata> mods)
    {
        // core SMAPI translations
        try
        {
            var translations = this.ReadTranslationFiles(Path.Combine(Constants.InternalFilesPath, "i18n"), out IList<string> errors);
            if (errors.Any() || !translations.Any())
            {
                this.Monitor.Log("SMAPI couldn't load some core translations. You may need to reinstall SMAPI.", LogLevel.Warn);
                foreach (string error in errors)
                    this.Monitor.Log($"  - {error}", LogLevel.Warn);
            }
            this.Translator.SetTranslations(translations);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            this.Monitor.Log($"SMAPI couldn't load its core translations: {ex.Message}", LogLevel.Warn);
        }

        // mod translations
        foreach (IModMetadata metadata in mods)
        {
            try
            {
                // top-level mod
                {
                    var translations = this.ReadTranslationFiles(Path.Combine(metadata.DirectoryPath, "i18n"), out IList<string> errors);
                    if (errors.Any())
                    {
                        metadata.LogAsMod("Mod couldn't load some translation files:", LogLevel.Warn);
                        foreach (string error in errors)
                            metadata.LogAsMod($"  - {error}", LogLevel.Warn);
                    }

                    metadata.Translations?.SetTranslations(translations);
                }

                // fake content packs
                foreach (ContentPack pack in metadata.GetFakeContentPacks())
                    this.ReloadTranslationsForTemporaryContentPack(metadata, pack);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                // An unreadable/vanishing translation folder for one mod must not abort startup.
                try
                {
                    metadata.LogAsMod($"Mod couldn't load its translation files: {ex.Message}", LogLevel.Warn);
                }
                catch
                {
                    // logging a translation failure must never break startup
                }
            }
        }
    }

    /// <summary>Load or reload translations for a temporary content pack created by a mod.</summary>
    /// <param name="parentMod">The parent mod which created the content pack.</param>
    /// <param name="contentPack">The content pack instance.</param>
    private void ReloadTranslationsForTemporaryContentPack(IModMetadata parentMod, ContentPack contentPack)
    {
        try
        {
            var translations = this.ReadTranslationFiles(Path.Combine(contentPack.DirectoryPath, "i18n"), out IList<string> errors);
            if (errors.Any())
            {
                parentMod.LogAsMod($"Generated content pack at '{PathUtilities.GetRelativePath(Constants.ModsPath, contentPack.DirectoryPath)}' couldn't load some translation files:", LogLevel.Warn);
                foreach (string error in errors)
                    parentMod.LogAsMod($"  - {error}", LogLevel.Warn);
            }

            contentPack.TranslationImpl.SetTranslations(translations);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            try
            {
                parentMod.LogAsMod($"Generated content pack at '{contentPack.DirectoryPath}' couldn't load its translation files: {ex.Message}", LogLevel.Warn);
            }
            catch
            {
                // logging a translation failure must never break startup
            }
        }
    }

    /// <summary>Read translations from a directory containing JSON translation files.</summary>
    /// <param name="folderPath">The folder path to search.</param>
    /// <param name="errors">The errors indicating why translation files couldn't be parsed, indexed by translation filename.</param>
    private IDictionary<string, IDictionary<string, string>> ReadTranslationFiles(string folderPath, out IList<string> errors)
    {
        JsonHelper jsonHelper = this.Toolkit.JsonHelper;

        // read translation files
        var translations = new Dictionary<string, IDictionary<string, string>>();
        errors = new List<string>();
        {
            bool hasRootFiles = false;

            foreach (var entry in this.GetTranslationFiles(folderPath, errors))
            {
                // don't allow both top-level and directory translations
                if (entry.isRootFile)
                    hasRootFiles = true;
                else if (hasRootFiles)
                {
                    errors.Add($"Found translations in both top-level files (like i18n/{translations.Keys.FirstOrDefault() ?? "example"}.json) and subfolders (like i18n/{entry.locale}/{entry.file.Name}). Only the top-level files will be used. You may need to delete and reinstall this mod.");
                    break;
                }

                // read file
                Dictionary<string, string>? data;
                try
                {
                    if (!jsonHelper.ReadJsonFileIfExists(entry.file.FullName, out data))
                    {
                        errors.Add($"{entry.relativePath} couldn't be read.");
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{entry.relativePath} couldn't be parsed: {ex.GetLogSummary()}");
                    continue;
                }

                // add translations
                if (!translations.TryGetValue(entry.locale, out IDictionary<string, string>? combinedData))
                    translations[entry.locale] = data;
                else
                {
                    foreach ((string key, string value) in data)
                    {
                        if (!combinedData.TryAdd(key, value))
                            errors.Add($"Ignored duplicate translation key '{key}' in {entry.relativePath}.");
                    }
                }
            }
        }

        // validate translations
        foreach (string locale in translations.Keys.ToArray())
        {
            // handle duplicates
            HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> duplicateKeys = new(StringComparer.OrdinalIgnoreCase);
            foreach (string key in translations[locale].Keys.ToArray())
            {
                if (!keys.Add(key))
                {
                    duplicateKeys.Add(key);
                    translations[locale].Remove(key);
                }
            }
            if (duplicateKeys.Any())
                errors.Add($"Found duplicate translation keys for {locale}: [{string.Join(", ", duplicateKeys)}]. Keys are case-insensitive.");
        }

        return translations;
    }

    /// <summary>Get the translation files to load. This returns top-level files like <c>fr.json</c> first, followed by locale directory files like <c>fr/example.json</c>.</summary>
    /// <param name="folderPath">The folder path to search.</param>
    /// <param name="errors">The errors indicating why the folder/entries couldn't be enumerated.</param>
    private IReadOnlyList<(string locale, bool isRootFile, string relativePath, FileInfo file)> GetTranslationFiles(string folderPath, IList<string> errors)
    {
        var results = new List<(string locale, bool isRootFile, string relativePath, FileInfo file)>();
        try
        {
            // get directory
            DirectoryInfo translationsDir = new(folderPath);
            if (!translationsDir.Exists)
                return results;

            // get <locale>.json files
            foreach (FileInfo file in translationsDir.EnumerateFiles("*.json"))
            {
                string locale = Path.GetFileNameWithoutExtension(file.Name.ToLower().Trim());

                results.Add(new(locale, true, file.Name, file));
            }

            // read <locale>/*.json files
            foreach (DirectoryInfo localeDir in translationsDir.EnumerateDirectories())
            {
                string locale = Path.GetFileName(localeDir.Name.ToLower().Trim());

                try
                {
                    foreach (FileInfo file in localeDir.EnumerateFiles("*.json"))
                    {
                        string relativePath = Path.GetRelativePath(translationsDir.FullName, file.FullName);

                        results.Add(new(locale, false, relativePath, file));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
                {
                    errors.Add($"folder '{localeDir.Name}' couldn't be read: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException or ArgumentException or NotSupportedException)
        {
            errors.Add($"translations folder '{folderPath}' couldn't be read: {ex.Message}");
        }

        return results;
    }

    /// <summary>Get the display name for the current graphics card, if available.</summary>
    private string? TryGetGraphicsDeviceName()
    {
#if SMAPI_FOR_WINDOWS
        try
        {
            return Game1.game1.GraphicsDevice?.Adapter?.Description;
        }
        catch
        {
            // return null if unavailable
        }
#endif

        return null;
    }

    /// <summary>Get a file lookup for the given directory.</summary>
    /// <param name="rootDirectory">The root path to scan.</param>
    private IFileLookup GetFileLookup(string rootDirectory)
    {
        try
        {
            // A missing SD folder (e.g. baked mod without its data directory) would otherwise throw DirectoryNotFoundException
            // when the case-insensitive lookup enumerates files; fall back to a non-enumerating minimal lookup.
            if (!Directory.Exists(rootDirectory))
                return new MinimalFileLookup(rootDirectory);

            return this.Settings.UseCaseInsensitivePaths
                ? CaseInsensitiveFileLookup.GetCachedFor(rootDirectory)
                : MinimalFileLookup.GetCachedFor(rootDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException or ArgumentException or NotSupportedException)
        {
            try
            {
                this.Monitor.Log($"Couldn't scan mod directory '{rootDirectory}'; using minimal file lookup: {ex.Message}", LogLevel.Warn);
            }
            catch
            {
                // logging must never break lookup
            }

            return new MinimalFileLookup(rootDirectory);
        }
    }

    /// <summary>Get the map display device which applies SMAPI features like tile rotation to loaded maps.</summary>
    /// <remarks>This only exists for backwards compatibility with Stardew Valley 1.6.14, and will be removed in the next SMAPI update. See <see cref="SGame.CreateDisplayDevice"/> instead.</remarks>
    private IDisplayDevice GetMapDisplayDevice_OBSOLETE()
    {
        return new SDisplayDevice(Game1.content, Game1.game1.GraphicsDevice);
    }

    /// <summary>Get the absolute path to the next available log file.</summary>
    private string GetLogPath()
    {
        // default path
        {
            FileInfo defaultFile = new(Path.Combine(Constants.LogDir, $"{Constants.LogFilename}.{Constants.LogExtension}"));
            if (!defaultFile.Exists)
                return defaultFile.FullName;
        }

        // get first disambiguated path
        for (int i = 2; i < int.MaxValue; i++)
        {
            FileInfo file = new(Path.Combine(Constants.LogDir, $"{Constants.LogFilename}.player-{i}.{Constants.LogExtension}"));
            if (!file.Exists)
                return file.FullName;
        }

        // should never happen
        throw new InvalidOperationException("Could not find an available log path.");
    }

    /// <summary>Delete normal (non-crash) log files created by SMAPI.</summary>
    private void PurgeNormalLogs()
    {
        try
        {
            DirectoryInfo logsDir = new(Constants.LogDir);
            if (!logsDir.Exists)
                return;

            foreach (FileInfo logFile in logsDir.EnumerateFiles())
            {
                // skip non-SMAPI file
                if (!logFile.Name.StartsWith(Constants.LogNamePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                // skip crash log
                if (logFile.FullName == Constants.FatalCrashLog)
                    continue;

                // delete file
                try
                {
                    FileUtilities.ForceDelete(logFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // ignore file if it's in use or the SD card is read-only
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            try
            {
                this.Monitor.Log($"Couldn't purge old SMAPI logs: {ex.Message}", LogLevel.Warn);
            }
            catch
            {
                // log cleanup must never abort startup
            }
        }
    }

    /// <summary>Immediately exit the game without saving. This should only be invoked when an irrecoverable fatal error happens that risks save corruption or game-breaking bugs.</summary>
    /// <param name="message">The fatal log message.</param>
    private void ExitGameImmediately(string message)
    {
        this.Monitor.LogFatal(message);
        this.LogManager.WriteCrashLog();

        this.ExitState = ExitState.Crash;
        this.Game.Exit();
    }

    /// <summary>Report a persistent update-loop crash with a crash log and a long-lived toast, without closing the game to the home menu.</summary>
    /// <param name="message">The fatal summary message.</param>
    private void ReportUpdateCrash(string message)
    {
        this.Monitor.LogFatal(message + " Keeping the game running and showing an error toast; see the SMAPI log.");
        ErrorOverlayBridge.Notify("Game update error", "Update failed repeatedly - see the SMAPI log", isError: true, 30_000);
        try
        {
            this.LogManager.WriteCrashLog();
        }
        catch
        {
            // crash-log bookkeeping must never make recovery worse
        }
    }

    /// <summary>Abort a failed/stalled save load: clear the game loader and return to the title screen so the player can pick another save or start a new game.</summary>
    private void ClearCurrentLoaderAndReturnToTitle()
    {
        try
        {
            SaveGame.IsProcessing = false;
        }
        catch
        {
            // best-effort cleanup of the abandoned loader
        }

        try
        {
            Game1.currentLoader = null;
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Could not clear the stalled save loader: {ex.Message}", LogLevel.Warn);
        }

        try
        {
            Game1.ExitToTitle(null);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Could not return to the title screen after a save load failure: {ex.Message}", LogLevel.Warn);
        }

        this.EndLoaderPumpSession();
    }

    /// <summary>End the active save-loader pump session and release its loading-screen hold (safe to call when no session is active).</summary>
    private void EndLoaderPumpSession()
    {
        this.LoaderPumpStarted = false;
        this.LoaderPumpLoader = null;
        this.LoaderLastStep = null;
        this.LoaderSaveParsed = false;
        this.LoaderYieldLogged = false;

        if (this.LoaderPumpHeld)
        {
            this.LoaderPumpHeld = false;
            try
            {
                LoadingProgress.Release();
            }
            catch
            {
                // cosmetic only
            }
        }
    }

    /// <summary>Start (and draw the first frame of) the "LOADING SAVE" loading-screen session so the save read/deserialize phase is covered.</summary>
    private void ShowSaveLoadingScreen()
    {
        try
        {
            Microsoft.Xna.Framework.Graphics.GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            LoadingProgress.Show(device, "LOADING SAVE", "PREPARING SAVE DATA - PLEASE WAIT");
        }
        catch
        {
            // the loading screen is cosmetic only
        }
    }

    /// <summary>Recover from a save that threw (faulted save task or serializer exception): log, show one toast, clear save-event latches and close the stuck save UI.</summary>
    private void RecoverFailedSave(SGame instance, Exception ex)
    {
        try
        {
            string key = "save|" + ex.GetType().FullName + "|" + ex.Message;
            if (this.SaveErrorThrottle.ShouldLog(key, out int suppressed))
            {
                string suppressedText = suppressed > 0 ? $" (same error repeated {suppressed} more time(s) in the last 10s; repeats are throttled)" : "";
                this.LogManager.MonitorForGame.Log($"Save failed - progress was NOT saved: {ex.GetLogSummary()}{suppressedText}", LogLevel.Error);
            }
        }
        catch
        {
            // logging must never make save recovery worse
        }

        ErrorOverlayBridge.Notify("Save failed", "Saving failed - progress was NOT saved. See the SMAPI log.", isError: true, 30_000);
        this.ClearSaveEventLatches(instance);
        this.CloseStuckSaveMenu();

        try
        {
            SaveGame.IsProcessing = false;
        }
        catch
        {
            // best-effort recovery
        }

        try
        {
            Game1.game1.IsSaving = false;
        }
        catch
        {
            // best-effort recovery
        }
    }

    /// <summary>Clear the save/create event latches so a failed save doesn't raise <c>Saved</c>/<c>DayStarted</c> on the next tick.</summary>
    private void ClearSaveEventLatches(SGame instance)
    {
        try
        {
            instance.IsBetweenSaveEvents = false;
            instance.IsBetweenCreateEvents = false;
        }
        catch
        {
            // best-effort recovery
        }
    }

    /// <summary>Close a stuck save menu: either a top-level <see cref="SaveGameMenu"/> or the private one owned by <see cref="ShippingMenu"/>.</summary>
    private void CloseStuckSaveMenu()
    {
        try
        {
            switch (Game1.activeClickableMenu)
            {
                case SaveGameMenu menu:
                    menu.exitThisMenu(false);
                    break;

                case ShippingMenu shipping:
                    {
                        Type type = typeof(ShippingMenu);
                        FieldInfo? saveMenuField = type.GetField("saveGameMenu", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (saveMenuField?.GetValue(shipping) is SaveGameMenu nested)
                        {
                            try
                            {
                                nested.Dispose();
                            }
                            catch
                            {
                                // best-effort cleanup of the nested menu
                            }

                            saveMenuField.SetValue(shipping, null);
                        }

                        type.GetField("savedYet", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.SetValue(shipping, true);
                    }
                    break;
            }
        }
        catch (Exception closeEx)
        {
            try
            {
                this.Monitor.Log($"Could not close the save menu after a save error: {closeEx.Message}", LogLevel.Warn);
            }
            catch
            {
                // recovery must never throw
            }
        }
    }

    /// <summary>Get the screen ID that should be logged to distinguish between players in split-screen mode, if any.</summary>
    private int? GetScreenIdForLog()
    {
        if (Context.ScreenId != 0 || (Context.IsWorldReady && Context.IsSplitScreen))
            return Context.ScreenId;

        return null;
    }


#if SMAPI_NO_JIT
    /// <summary>Load SMAPI's internal mod metadata database, falling back to an empty database if the file isn't present on the host.</summary>
    /// <param name="toolkit">The mod toolkit.</param>
    private ModDatabase LoadModDatabaseForNoJit(ModToolkit toolkit)
    {
        try
        {
            if (File.Exists(Constants.ApiMetadataPath))
                return toolkit.GetModDatabase(Constants.ApiMetadataPath);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Couldn't load SMAPI's internal metadata file; continuing without compatibility records. Technical details: {ex.GetLogSummary()}", LogLevel.Warn);
            return new ModDatabase();
        }

        this.Monitor.Log("SMAPI's internal metadata file isn't present on this host; continuing without compatibility records.", LogLevel.Debug);
        return new ModDatabase();
    }

    /// <summary>Build mod metadata from the bake-time catalog instead of scanning the mods folder and loading DLLs.</summary>
    /// <param name="catalog">The baked mod catalog.</param>
    /// <param name="modDatabase">Handles access to SMAPI's internal mod metadata list.</param>
    private IModMetadata[] ReadBakedModManifests(IBakedModCatalog catalog, ModDatabase modDatabase)
    {
        List<IModMetadata> mods = new();

        foreach (BakedModEntry entry in catalog.Mods)
        {
            IManifest manifest = entry.Manifest;
            ModDataRecordVersionedFields? dataRecord = modDatabase.Get(manifest.UniqueID)?.GetVersionedFields(manifest);
            if (dataRecord?.UpdateKey is not null && manifest is StardewModdingAPI.Toolkit.Serialization.Models.Manifest toolkitManifest)
                toolkitManifest.OverrideUpdateKeys(dataRecord.UpdateKey);

            string displayName = !string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Name : manifest.UniqueID;
            mods.Add(new ModMetadata(displayName, entry.DirectoryPath, Constants.ModsPath, manifest, dataRecord, isIgnored: false));
        }

        return mods.ToArray();
    }
#endif


    /*********
    ** Private types
    *********/
    /// <summary>A queued console command to run during the update loop.</summary>
    /// <param name="Command">The command which can handle the input.</param>
    /// <param name="Name">The parsed command name.</param>
    /// <param name="Args">The parsed command arguments.</param>
    private readonly record struct QueuedCommand(Command Command, string Name, string[] Args);
}
