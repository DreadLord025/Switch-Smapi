using System;
using System.Reflection;
using HarmonyLib;
using SwitchSMAPI.Framework.Events;
using SwitchSMAPI.Framework.Input;
using SwitchSMAPI.Framework.Logging;
using Microsoft.Xna.Framework;

namespace SwitchSMAPI.Framework.Patching {

    /// <summary>
    /// Applies all internal Switch-SMAPI Harmony patches and wires them to the
    /// <see cref="EventManager"/> so mods receive events.
    /// </summary>
    internal static class GamePatcher {

        private static Harmony?       s_harmony;
        private static EventManager?  s_events;
        private static InputHelper?   s_input;
        private static IMonitor?      s_monitor;
        private static uint           s_ticks;

        // Reference to the live Game1 type resolved at apply-time
        private static Type? s_game1;

        public static EventManager? Events => s_events;
        public static InputHelper?  Input  => s_input;

        public static void Apply(EventManager events, InputHelper input, IMonitor monitor) {
            s_events  = events;
            s_input   = input;
            s_monitor = monitor;
            s_harmony = new Harmony("com.switch-smapi.core");

            s_game1 = Type.GetType("StardewValley.Game1, Stardew Valley");
            if (s_game1 == null) {
                monitor.Log("Could not resolve StardewValley.Game1 — event patches skipped", LogLevel.Warn);
                return;
            }

            // Each patch group is isolated: one missing method or Harmony failure
            // must not prevent the remaining patches from being applied.
            RunPatch("Update", PatchUpdate);
            RunPatch("Draw", PatchDraw);
            RunPatch("NewDay", PatchNewDay);
            RunPatch("Save", PatchSave);
            RunPatch("LoadSave", PatchLoadSave);
            RunPatch("ExitToTitle", PatchExitToTitle);
            RunPatch("ActiveMenuChanged", PatchActiveMenuChanged);
            RunPatch("TimePassed", PatchTimePassed);

            monitor.Log("Applied all SMAPI Harmony patches", LogLevel.Debug);
        }

        private static void RunPatch(string name, Action patch) {
            try {
                patch();
            } catch (Exception ex) {
                s_monitor?.Log($"Failed to apply '{name}' patch: {ex.Message}", LogLevel.Warn);
            }
        }

        // ── Game1.Update() ────────────────────────────────────────────────────

        private static void PatchUpdate() {
            var original = s_game1!.GetMethod("Update",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Microsoft.Xna.Framework.GameTime) }, null);

            if (original == null) {
                s_monitor!.Log("Could not find Game1.Update — UpdateTicked event unavailable", LogLevel.Warn);
                return;
            }

            s_harmony!.Patch(original,
                prefix:  new HarmonyMethod(typeof(GamePatcher), nameof(Game1_Update_Prefix)),
                postfix: new HarmonyMethod(typeof(GamePatcher), nameof(Game1_Update_Postfix)));
        }

        private static void Game1_Update_Prefix() {
            try {
                s_input?.BeginTick();
                s_events?.RaiseUpdateTicking(s_ticks);
            } catch (Exception ex) {
                s_monitor?.Log($"Error in UpdateTicking: {ex}", LogLevel.Error);
            }
        }

        private static void Game1_Update_Postfix() {
            try {
                ++s_ticks;
                s_events?.RaiseUpdateTicked(s_ticks);
            } catch (Exception ex) {
                s_monitor?.Log($"Error in UpdateTicked: {ex}", LogLevel.Error);
            }
        }

        // ── Game1.Draw() ──────────────────────────────────────────────────────

        private static void PatchDraw() {
            var original = s_game1!.GetMethod("Draw",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Microsoft.Xna.Framework.GameTime) }, null);

            if (original == null) return;

            s_harmony!.Patch(original,
                prefix:  new HarmonyMethod(typeof(GamePatcher), nameof(Game1_Draw_Prefix)),
                postfix: new HarmonyMethod(typeof(GamePatcher), nameof(Game1_Draw_Postfix)));
        }

        private static void Game1_Draw_Prefix() {
            try { s_events?.RaiseRendering(); }
            catch (Exception ex) { s_monitor?.Log($"Error in Rendering: {ex}", LogLevel.Error); }
        }

        private static void Game1_Draw_Postfix() {
            try { s_events?.RaiseRendered(); }
            catch (Exception ex) { s_monitor?.Log($"Error in Rendered: {ex}", LogLevel.Error); }
        }

        // ── Game1.newDayAfterFade() ───────────────────────────────────────────

        private static void PatchNewDay() {
            var original = s_game1!.GetMethod("newDayAfterFade",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (original == null) return;

            s_harmony!.Patch(original,
                postfix: new HarmonyMethod(typeof(GamePatcher), nameof(Game1_NewDay_Postfix)));
        }

        private static void Game1_NewDay_Postfix() {
            try {
                s_events?.RaiseDayStarted();
            } catch (Exception ex) {
                s_monitor?.Log($"Error in DayStarted: {ex}", LogLevel.Error);
            }
        }

        // ── SaveGame.Save() ───────────────────────────────────────────────────

        private static void PatchSave() {
            var saveType = Type.GetType("StardewValley.SaveGame, Stardew Valley");
            if (saveType == null) return;

            var saveMethod = saveType.GetMethod("Save",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (saveMethod == null) return;

            s_harmony!.Patch(saveMethod,
                prefix:  new HarmonyMethod(typeof(GamePatcher), nameof(SaveGame_Save_Prefix)),
                postfix: new HarmonyMethod(typeof(GamePatcher), nameof(SaveGame_Save_Postfix)));
        }

        private static void SaveGame_Save_Prefix()  => s_events?.RaiseSaving();
        private static void SaveGame_Save_Postfix() => s_events?.RaiseSaved();

        // ── Game1.loadForNewGame() / loadDataToLocations() ────────────────────

        private static void PatchLoadSave() {
            // loadForNewGame fires when a new save is started; afterLoad fires on continue
            TryPatch(s_game1!, "loadForNewGame",
                postfix: nameof(Game1_SaveLoaded_Postfix));
            TryPatch(s_game1!, "afterLoadSave",
                postfix: nameof(Game1_SaveLoaded_Postfix));
        }

        private static void Game1_SaveLoaded_Postfix() {
            try { s_events?.RaiseSaveLoaded(); }
            catch (Exception ex) { s_monitor?.Log($"Error in SaveLoaded: {ex}", LogLevel.Error); }
        }

        // ── Game1.exitActiveMenu() / activeClickableMenu setter ───────────────

        private static void PatchActiveMenuChanged() {
            // Game1.activeClickableMenu may be a property (setter) or a field depending
            // on the game version; try the property setter first, then the legacy name.
            var prop = s_game1!.GetProperty("activeClickableMenu",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var setter = prop?.GetSetMethod(true);
            if (setter != null) {
                s_harmony!.Patch(setter,
                    prefix: new HarmonyMethod(typeof(GamePatcher), nameof(Game1_MenuChanged_Prefix)));
                return;
            }
            TryPatch(s_game1!, "set_activeClickableMenu",
                prefix: nameof(Game1_MenuChanged_Prefix));
        }

        private static object? s_lastMenu;
        private static void Game1_MenuChanged_Prefix(object? __0) {
            try {
                object? oldMenu = s_lastMenu;
                s_lastMenu = __0;
                s_events?.RaiseMenuChanged(oldMenu, __0);
            } catch { /* suppress */ }
        }

        // ── Game1.exitToTitle() ───────────────────────────────────────────────

        private static void PatchExitToTitle() {
            TryPatch(s_game1!, "exitToTitle",
                postfix: nameof(Game1_ExitToTitle_Postfix));
        }

        private static void Game1_ExitToTitle_Postfix() {
            try { s_events?.RaiseReturnedToTitle(); }
            catch { /* suppress */ }
        }

        // ── Game1.performTenMinuteClockUpdate() ───────────────────────────────

        private static void PatchTimePassed() {
            TryPatch(s_game1!, "performTenMinuteClockUpdate",
                prefix: nameof(Game1_TimePassed_Prefix));
        }

        private static int s_lastTime;
        private static void Game1_TimePassed_Prefix() {
            try {
                int newTime = GetGameTime();
                if (newTime != s_lastTime) {
                    s_events?.RaiseTimeChanged(s_lastTime, newTime);
                    s_lastTime = newTime;
                }
            } catch { /* suppress */ }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void TryPatch(Type type, string methodName,
                                     string? prefix = null, string? postfix = null) {
            var method = type.GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public   | BindingFlags.NonPublic);

            if (method == null) {
                s_monitor?.Log($"Patch target '{type.Name}.{methodName}' not found — skipped", LogLevel.Debug);
                return;
            }

            try {
                HarmonyMethod? pre  = prefix  != null ? new HarmonyMethod(typeof(GamePatcher), prefix)  : null;
                HarmonyMethod? post = postfix != null ? new HarmonyMethod(typeof(GamePatcher), postfix) : null;
                s_harmony!.Patch(method, prefix: pre, postfix: post);
            } catch (Exception ex) {
                s_monitor?.Log($"Harmony patch failed for '{type.Name}.{methodName}': {ex.Message}", LogLevel.Warn);
            }
        }

        private static Type? s_game1Type;
        private static System.Reflection.FieldInfo? s_timeOfDayField;
        private static bool s_timeLookupDone;

        private static int GetGameTime() {
            try {
                if (!s_timeLookupDone) {
                    s_timeLookupDone = true;
                    s_game1Type = Type.GetType("StardewValley.Game1, Stardew Valley");
                    s_timeOfDayField = s_game1Type?.GetField("timeOfDay",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (s_timeOfDayField == null) return 0;
                object? value = s_timeOfDayField.GetValue(null);
                return value is int time ? time : 0;
            } catch { return 0; }
        }
    }
}
