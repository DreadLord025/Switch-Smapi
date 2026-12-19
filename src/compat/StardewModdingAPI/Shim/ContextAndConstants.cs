using System;

namespace StardewModdingAPI {

    /// <summary>Provides information about the current game state (Switch shim).</summary>
    public static class Context {
        public static bool IsGameLaunched { get; internal set; }
        public static bool IsWorldReady { get; internal set; }
        public static bool IsPlayerFree => IsWorldReady;
        public static bool CanPlayerMove => IsPlayerFree;
        public static bool IsInDrawLoop { get; internal set; }

        public static int ScreenId => 0;
        public static bool IsMultiplayer => false;
        public static bool IsOnHostComputer => true;
        public static bool IsSplitScreen => false;
        public static bool HasRemotePlayers => false;
        public static bool IsMainPlayer => true;

        public static bool HasScreenId(int id) => id == 0;

        internal static int LastRemovedScreenId => -1;
        internal static Enums.LoadStage LoadStage { get; set; } = Enums.LoadStage.None;
    }

    /// <summary>Public constants exposed by SMAPI; adapted for the Switch environment.</summary>
    public static class Constants {
        private const string SdRoot = "sdmc:/SMAPI";

        public static ISemanticVersion ApiVersion { get; } = new SemanticVersion(4, 5, 2);
        public static ISemanticVersion MinimumGameVersion { get; } = new SemanticVersion(1, 6, 14);
        public static int? MinimumGameBuild { get; } = null;
        public static ISemanticVersion? MaximumGameVersion { get; } = null;
        public static GamePlatform TargetPlatform { get; } = GamePlatform.Switch;
        public static GameFramework GameFramework { get; } = GameFramework.MonoGame;

        public static string GamePath => SdRoot;
        public static string ContentPath => SdRoot + "/Content";
        public static string DataPath => SdRoot;
        public static string LogDir => SdRoot + "/logs";
        public static string SavesPath => SdRoot + "/Saves";
        public static string? SaveFolderName => null;
        public static string? CurrentSavePath => null;
    }
}
