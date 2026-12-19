using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Enums;
using StardewModdingAPI.Events;
using StardewModdingAPI.Framework.Input;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using InternalEvents      = SwitchSMAPI.Framework.Events.EventManager;
using InternalInput       = SwitchSMAPI.Framework.Input.InputHelper;
using InternalSButton     = SwitchSMAPI.Framework.Events.SButton;
using InternalCursor      = SwitchSMAPI.Framework.Events.ICursorPosition;
using InternalSkillType   = SwitchSMAPI.Framework.Events.SkillType;

namespace StardewModdingAPI.Framework {

    /// <summary>Implements upstream <see cref="IModEvents"/> by bridging internal events.</summary>
    internal sealed class SmapiModEvents : IModEvents {
        public IContentEvents Content { get; }
        public IDisplayEvents Display { get; }
        public IGameLoopEvents GameLoop { get; }
        public IInputEvents Input { get; }
        public IMultiplayerEvents Multiplayer { get; }
        public IPlayerEvents Player { get; }
        public IWorldEvents World { get; }
        public ISpecializedEvents Specialized { get; }

        public SmapiModEvents(InternalEvents source, InternalInput inputHelper) {
            var gameLoop = new SmapiGameLoopEvents();
            var display  = new SmapiDisplayEvents();
            var world    = new SmapiWorldEvents();
            var player   = new SmapiPlayerEvents();
            var input    = new SmapiInputEvents(inputHelper);
            var mp       = new SmapiMultiplayerEvents();
            var content  = new SmapiContentEvents();
            var spec     = new SmapiSpecializedEvents();

            GameLoop = gameLoop;
            Display = display;
            World = world;
            Player = player;
            Input = input;
            Multiplayer = mp;
            Content = content;
            Specialized = spec;

            Wire(source, inputHelper, gameLoop, display, world, player, input, mp, spec);
        }

        private static void Wire(
            InternalEvents source,
            InternalInput inputHelper,
            SmapiGameLoopEvents gameLoop,
            SmapiDisplayEvents display,
            SmapiWorldEvents world,
            SmapiPlayerEvents player,
            SmapiInputEvents input,
            SmapiMultiplayerEvents multiplayer,
            SmapiSpecializedEvents specialized)
        {
            // Game loop
            source.GameLoop.GameLaunched    += (_, _) => gameLoop.RaiseGameLaunched();
            source.GameLoop.ReturnedToTitle += (_, _) => gameLoop.RaiseReturnedToTitle();
            source.GameLoop.UpdateTicking   += (_, e) => { SCore.TicksElapsed = e.Ticks; gameLoop.RaiseUpdateTicking(); specialized.RaiseUpdateTicking(); };
            source.GameLoop.UpdateTicked    += (_, e) => { SCore.TicksElapsed = e.Ticks; gameLoop.RaiseUpdateTicked(); specialized.RaiseUpdateTicked(); };
            source.GameLoop.OneSecondUpdateTicking += (_, e) => { SCore.TicksElapsed = e.Ticks; gameLoop.RaiseOneSecondUpdateTicking(); };
            source.GameLoop.OneSecondUpdateTicked  += (_, e) => { SCore.TicksElapsed = e.Ticks; gameLoop.RaiseOneSecondUpdateTicked(); };
            source.GameLoop.SaveCreating    += (_, _) => gameLoop.RaiseSaveCreating();
            source.GameLoop.SaveCreated     += (_, _) => gameLoop.RaiseSaveCreated();
            source.GameLoop.Saving          += (_, _) => gameLoop.RaiseSaving();
            source.GameLoop.Saved           += (_, _) => gameLoop.RaiseSaved();
            source.GameLoop.SaveLoaded      += (_, _) => { Context.IsWorldReady = true; gameLoop.RaiseSaveLoaded(); };
            source.GameLoop.DayStarted      += (_, _) => gameLoop.RaiseDayStarted();
            source.GameLoop.DayEnding       += (_, _) => gameLoop.RaiseDayEnding();
            source.GameLoop.TimeChanged     += (_, e) => gameLoop.RaiseTimeChanged(e.OldTime, e.NewTime);

            // Display
            source.Display.MenuChanged         += (_, e) => display.RaiseMenuChanged(e.OldMenu as IClickableMenu, e.NewMenu as IClickableMenu);
            source.Display.Rendering           += (_, _) => display.RaiseRendering();
            source.Display.Rendered            += (_, _) => display.RaiseRendered();
            source.Display.RenderingHud        += (_, _) => display.RaiseRenderingHud();
            source.Display.RenderedHud         += (_, _) => display.RaiseRenderedHud();
            source.Display.RenderingWorld      += (_, _) => display.RaiseRenderingWorld();
            source.Display.RenderedWorld       += (_, _) => display.RaiseRenderedWorld();
            source.Display.RenderingActiveMenu += (_, _) => display.RaiseRenderingActiveMenu();
            source.Display.RenderedActiveMenu  += (_, _) => display.RaiseRenderedActiveMenu();
            source.Display.WindowResized       += (_, e) => display.RaiseWindowResized(e.OldSize, e.NewSize);

            // World
            source.World.LocationListChanged += (_, e) => world.RaiseLocationListChanged(e.Added, e.Removed);
            source.World.NpcListChanged += (_, e) => world.RaiseNpcListChanged(e.Location as GameLocation, Cast<NPC>(e.Added), Cast<NPC>(e.Removed));
            source.World.ObjectListChanged += (_, e) => world.RaiseObjectListChanged(
                e.Location as GameLocation,
                ConvertPairs<StardewValley.Object>(e.Added),
                ConvertPairs<StardewValley.Object>(e.Removed));
            source.World.ChestInventoryChanged += (_, e) => world.RaiseChestInventoryChanged(
                e.Chest as Chest, e.Location as GameLocation,
                Cast<Item>(e.Added).ToArray(), Cast<Item>(e.Removed).ToArray(),
                e.QuantityChanged.OfType<ItemStackSizeChange>().ToArray());
            source.World.TerrainFeatureListChanged += (_, e) => world.RaiseTerrainFeatureListChanged(
                e.Location as GameLocation,
                ConvertPairs<TerrainFeature>(e.Added),
                ConvertPairs<TerrainFeature>(e.Removed));
            source.World.FurnitureListChanged += (_, e) => world.RaiseFurnitureListChanged(e.Location as GameLocation, Cast<Furniture>(e.Added), Cast<Furniture>(e.Removed));
            source.World.DebrisListChanged += (_, e) => world.RaiseDebrisListChanged(e.Location as GameLocation, Cast<Debris>(e.Added), Cast<Debris>(e.Removed));
            source.World.LargeTerrainFeatureListChanged += (_, e) => world.RaiseLargeTerrainFeatureListChanged(e.Location as GameLocation, Cast<LargeTerrainFeature>(e.Added), Cast<LargeTerrainFeature>(e.Removed));
            source.World.BuildingListChanged += (_, e) => world.RaiseBuildingListChanged(e.Location as GameLocation, Cast<Building>(e.Added), Cast<Building>(e.Removed));

            // Player
            source.Player.InventoryChanged += (_, e) => {
                if (e.Player is Farmer farmer) {
                    player.RaiseInventoryChanged(
                        farmer,
                        Cast<Item>(e.Added).ToArray(),
                        Cast<Item>(e.Removed).ToArray(),
                        e.QuantityChanged.OfType<ItemStackSizeChange>().ToArray());
                }
            };
            source.Player.LevelChanged += (_, e) => {
                if (e.Player is Farmer farmer)
                    player.RaiseLevelChanged(farmer, (SkillType)(int)e.Skill, e.OldLevel, e.NewLevel);
            };
            source.Player.Warped += (_, e) => {
                if (e.Player is Farmer farmer && e.OldLocation is GameLocation from && e.NewLocation is GameLocation to)
                    player.RaiseWarped(farmer, from, to);
            };

            // Input
            source.Input.ButtonPressed += (_, e) => input.RaiseButtonPressed(
                SButtonConverter.ToCompat(e.Button), new CursorAdapter(e.Cursor), inputHelper);
            source.Input.ButtonReleased += (_, e) => input.RaiseButtonReleased(
                SButtonConverter.ToCompat(e.Button), new CursorAdapter(e.Cursor), inputHelper);
            source.Input.ButtonsChanged += (_, e) => input.RaiseButtonsChanged(
                new CursorAdapter(e.Cursor),
                e.Pressed.Select(SButtonConverter.ToCompat),
                e.Released.Select(SButtonConverter.ToCompat),
                e.Held.Select(SButtonConverter.ToCompat),
                inputHelper);
            source.Input.CursorMoved += (_, e) => input.RaiseCursorMoved(
                new CursorAdapter(e.OldPosition), new CursorAdapter(e.NewPosition));
            source.Input.MouseWheelScrolled += (_, e) => input.RaiseMouseWheelScrolled(
                new CursorAdapter(e.Position), e.OldValue, e.NewValue);

            // Multiplayer
            source.Multiplayer.PeerConnected += (_, e) => multiplayer.RaisePeerConnected(new PeerAdapter(e.Peer));
            source.Multiplayer.PeerDisconnected += (_, e) => multiplayer.RaisePeerDisconnected(new PeerAdapter(e.Peer));
            source.Multiplayer.ModMessageReceived += (_, e) =>
                multiplayer.RaiseModMessageReceived(e.FromPlayerID, e.FromModID, e.Type, "{}");
        }

        private static IEnumerable<T> Cast<T>(IEnumerable<object> source)
            => source == null ? Enumerable.Empty<T>() : source.OfType<T>();

        private static IEnumerable<KeyValuePair<Vector2, T>> ConvertPairs<T>(IEnumerable<KeyValuePair<Vector2, object>> source)
        {
            if (source == null) yield break;
            foreach (var pair in source) {
                if (pair.Value is T typed)
                    yield return new KeyValuePair<Vector2, T>(pair.Key, typed);
            }
        }

        internal sealed class CursorAdapter : ICursorPosition {
            private readonly InternalCursor _inner;
            public CursorAdapter(InternalCursor inner) => _inner = inner;
            public Vector2 ScreenPixels => _inner.ScreenPixels;
            public Vector2 Tile => _inner.Tile;
            public Vector2 AbsolutePixels => _inner.AbsolutePixels;
            public Vector2 GrabTile => _inner.Tile;
            public Vector2 GetScaledAbsolutePixels() => _inner.AbsolutePixels;
            public Vector2 GetScaledScreenPixels() => _inner.ScreenPixels;
            public bool Equals(ICursorPosition? other)
                => other != null && ScreenPixels == other.ScreenPixels && AbsolutePixels == other.AbsolutePixels;
            public override bool Equals(object? obj) => obj is ICursorPosition other && Equals(other);
            public override int GetHashCode() => ScreenPixels.GetHashCode() ^ AbsolutePixels.GetHashCode();
        }

        internal sealed class PeerAdapter : IMultiplayerPeer {
            private readonly SwitchSMAPI.Framework.Events.IMultiplayerPeer _inner;
            public PeerAdapter(SwitchSMAPI.Framework.Events.IMultiplayerPeer inner) => _inner = inner;
            public long PlayerID => _inner.PlayerID;
            public bool IsHost => _inner.IsHost;
            public bool IsSplitScreen => false;
            public bool HasSmapi => _inner.HasSmapi;
            public int? ScreenID => null;
            public GamePlatform? Platform => GamePlatform.Switch;
            public ISemanticVersion? GameVersion => SmapiMultiplayerHelper.ParseVersion(_inner.GameVersion);
            public ISemanticVersion? ApiVersion => SmapiMultiplayerHelper.ParseVersion(_inner.SmapiVersion);
            public IEnumerable<IMultiplayerPeerMod> Mods => Enumerable.Empty<IMultiplayerPeerMod>();
            public IMultiplayerPeerMod? GetMod(string? id) => null;
        }
    }

    // ── Event group implementations ──────────────────────────────────────────

    internal sealed class SmapiGameLoopEvents : IGameLoopEvents {
        public event EventHandler<GameLaunchedEventArgs>? GameLaunched;
        public event EventHandler<UpdateTickingEventArgs>? UpdateTicking;
        public event EventHandler<UpdateTickedEventArgs>? UpdateTicked;
        public event EventHandler<OneSecondUpdateTickingEventArgs>? OneSecondUpdateTicking;
        public event EventHandler<OneSecondUpdateTickedEventArgs>? OneSecondUpdateTicked;
        public event EventHandler<SaveCreatingEventArgs>? SaveCreating;
        public event EventHandler<SaveCreatedEventArgs>? SaveCreated;
        public event EventHandler<SavingEventArgs>? Saving;
        public event EventHandler<SavedEventArgs>? Saved;
        public event EventHandler<SaveLoadedEventArgs>? SaveLoaded;
        public event EventHandler<DayStartedEventArgs>? DayStarted;
        public event EventHandler<DayEndingEventArgs>? DayEnding;
        public event EventHandler<TimeChangedEventArgs>? TimeChanged;
        public event EventHandler<ReturnedToTitleEventArgs>? ReturnedToTitle;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseGameLaunched() => Raise(GameLaunched, new GameLaunchedEventArgs());
        public void RaiseReturnedToTitle() => Raise(ReturnedToTitle, new ReturnedToTitleEventArgs());
        public void RaiseUpdateTicking() => Raise(UpdateTicking, new UpdateTickingEventArgs());
        public void RaiseUpdateTicked() => Raise(UpdateTicked, new UpdateTickedEventArgs());
        public void RaiseOneSecondUpdateTicking() => Raise(OneSecondUpdateTicking, new OneSecondUpdateTickingEventArgs());
        public void RaiseOneSecondUpdateTicked() => Raise(OneSecondUpdateTicked, new OneSecondUpdateTickedEventArgs());
        public void RaiseSaveCreating() => Raise(SaveCreating, new SaveCreatingEventArgs());
        public void RaiseSaveCreated() => Raise(SaveCreated, new SaveCreatedEventArgs());
        public void RaiseSaving() => Raise(Saving, new SavingEventArgs());
        public void RaiseSaved() => Raise(Saved, new SavedEventArgs());
        public void RaiseSaveLoaded() => Raise(SaveLoaded, new SaveLoadedEventArgs());
        public void RaiseDayStarted() => Raise(DayStarted, new DayStartedEventArgs());
        public void RaiseDayEnding() => Raise(DayEnding, new DayEndingEventArgs());
        public void RaiseTimeChanged(int oldTime, int newTime) => Raise(TimeChanged, new TimeChangedEventArgs(oldTime, newTime));
    }

    internal sealed class SmapiDisplayEvents : IDisplayEvents {
        public event EventHandler<MenuChangedEventArgs>? MenuChanged;
        public event EventHandler<RenderingStepEventArgs>? RenderingStep;
        public event EventHandler<RenderedStepEventArgs>? RenderedStep;
        public event EventHandler<RenderingEventArgs>? Rendering;
        public event EventHandler<RenderedEventArgs>? Rendered;
        public event EventHandler<RenderingWorldEventArgs>? RenderingWorld;
        public event EventHandler<RenderedWorldEventArgs>? RenderedWorld;
        public event EventHandler<RenderingActiveMenuEventArgs>? RenderingActiveMenu;
        public event EventHandler<RenderedActiveMenuEventArgs>? RenderedActiveMenu;
        public event EventHandler<RenderingHudEventArgs>? RenderingHud;
        public event EventHandler<RenderedHudEventArgs>? RenderedHud;
        public event EventHandler<WindowResizedEventArgs>? WindowResized;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseMenuChanged(IClickableMenu? oldMenu, IClickableMenu? newMenu)
            => Raise(MenuChanged, new MenuChangedEventArgs(oldMenu, newMenu));
        public void RaiseRendering() => Raise(Rendering, new RenderingEventArgs());
        public void RaiseRendered() => Raise(Rendered, new RenderedEventArgs());
        public void RaiseRenderingHud() => Raise(RenderingHud, new RenderingHudEventArgs());
        public void RaiseRenderedHud() => Raise(RenderedHud, new RenderedHudEventArgs());
        public void RaiseRenderingWorld() => Raise(RenderingWorld, new RenderingWorldEventArgs());
        public void RaiseRenderedWorld() => Raise(RenderedWorld, new RenderedWorldEventArgs());
        public void RaiseRenderingActiveMenu() => Raise(RenderingActiveMenu, new RenderingActiveMenuEventArgs());
        public void RaiseRenderedActiveMenu() => Raise(RenderedActiveMenu, new RenderedActiveMenuEventArgs());
        public void RaiseWindowResized(Point oldSize, Point newSize) => Raise(WindowResized, new WindowResizedEventArgs(oldSize, newSize));
    }

    internal sealed class SmapiWorldEvents : IWorldEvents {
        public event EventHandler<LocationListChangedEventArgs>? LocationListChanged;
        public event EventHandler<BuildingListChangedEventArgs>? BuildingListChanged;
        public event EventHandler<DebrisListChangedEventArgs>? DebrisListChanged;
        public event EventHandler<LargeTerrainFeatureListChangedEventArgs>? LargeTerrainFeatureListChanged;
        public event EventHandler<NpcListChangedEventArgs>? NpcListChanged;
        public event EventHandler<ObjectListChangedEventArgs>? ObjectListChanged;
        public event EventHandler<ChestInventoryChangedEventArgs>? ChestInventoryChanged;
        public event EventHandler<TerrainFeatureListChangedEventArgs>? TerrainFeatureListChanged;
        public event EventHandler<FurnitureListChangedEventArgs>? FurnitureListChanged;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseLocationListChanged(IEnumerable<object> added, IEnumerable<object> removed)
            => Raise(LocationListChanged, new LocationListChangedEventArgs(added.OfType<GameLocation>(), removed.OfType<GameLocation>()));
        public void RaiseNpcListChanged(GameLocation? location, IEnumerable<NPC> added, IEnumerable<NPC> removed) {
            if (location != null) Raise(NpcListChanged, new NpcListChangedEventArgs(location, added, removed));
        }
        public void RaiseObjectListChanged(GameLocation? location, IEnumerable<KeyValuePair<Vector2, StardewValley.Object>> added, IEnumerable<KeyValuePair<Vector2, StardewValley.Object>> removed) {
            if (location != null) Raise(ObjectListChanged, new ObjectListChangedEventArgs(location, added, removed));
        }
        public void RaiseChestInventoryChanged(Chest? chest, GameLocation? location, Item[] added, Item[] removed, ItemStackSizeChange[] quantityChanged) {
            if (chest != null && location != null) Raise(ChestInventoryChanged, new ChestInventoryChangedEventArgs(chest, location, added, removed, quantityChanged));
        }
        public void RaiseTerrainFeatureListChanged(GameLocation? location, IEnumerable<KeyValuePair<Vector2, TerrainFeature>> added, IEnumerable<KeyValuePair<Vector2, TerrainFeature>> removed) {
            if (location != null) Raise(TerrainFeatureListChanged, new TerrainFeatureListChangedEventArgs(location, added, removed));
        }
        public void RaiseFurnitureListChanged(GameLocation? location, IEnumerable<Furniture> added, IEnumerable<Furniture> removed) {
            if (location != null) Raise(FurnitureListChanged, new FurnitureListChangedEventArgs(location, added, removed));
        }
        public void RaiseDebrisListChanged(GameLocation? location, IEnumerable<Debris> added, IEnumerable<Debris> removed) {
            if (location != null) Raise(DebrisListChanged, new DebrisListChangedEventArgs(location, added, removed));
        }
        public void RaiseLargeTerrainFeatureListChanged(GameLocation? location, IEnumerable<LargeTerrainFeature> added, IEnumerable<LargeTerrainFeature> removed) {
            if (location != null) Raise(LargeTerrainFeatureListChanged, new LargeTerrainFeatureListChangedEventArgs(location, added, removed));
        }
        public void RaiseBuildingListChanged(GameLocation? location, IEnumerable<Building> added, IEnumerable<Building> removed) {
            if (location != null) Raise(BuildingListChanged, new BuildingListChangedEventArgs(location, added, removed));
        }
    }

    internal sealed class SmapiPlayerEvents : IPlayerEvents {
        public event EventHandler<InventoryChangedEventArgs>? InventoryChanged;
        public event EventHandler<LevelChangedEventArgs>? LevelChanged;
        public event EventHandler<WarpedEventArgs>? Warped;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseInventoryChanged(Farmer player, Item[] added, Item[] removed, ItemStackSizeChange[] quantityChanged)
            => Raise(InventoryChanged, new InventoryChangedEventArgs(player, added, removed, quantityChanged));
        public void RaiseLevelChanged(Farmer player, SkillType skill, int oldLevel, int newLevel)
            => Raise(LevelChanged, new LevelChangedEventArgs(player, skill, oldLevel, newLevel));
        public void RaiseWarped(Farmer player, GameLocation oldLocation, GameLocation newLocation)
            => Raise(Warped, new WarpedEventArgs(player, oldLocation, newLocation));
    }

    internal sealed class SmapiInputEvents : IInputEvents {
        private readonly InternalInput _input;
        public event EventHandler<ButtonsChangedEventArgs>? ButtonsChanged;
        public event EventHandler<ButtonPressedEventArgs>? ButtonPressed;
        public event EventHandler<ButtonReleasedEventArgs>? ButtonReleased;
        public event EventHandler<CursorMovedEventArgs>? CursorMoved;
        public event EventHandler<MouseWheelScrolledEventArgs>? MouseWheelScrolled;

        public SmapiInputEvents(InternalInput input) => _input = input;

        private SInputState Snapshot() => new SInputState(
            isDown: b => _input.IsDown(SButtonConverter.ToInternal(b)),
            isSuppressed: b => _input.IsSuppressed(SButtonConverter.ToInternal(b)));

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseButtonPressed(SButton button, ICursorPosition cursor, InternalInput input)
            => Raise(ButtonPressed, new ButtonPressedEventArgs(button, cursor, Snapshot()));

        public void RaiseButtonReleased(SButton button, ICursorPosition cursor, InternalInput input)
            => Raise(ButtonReleased, new ButtonReleasedEventArgs(button, cursor, Snapshot()));

        public void RaiseButtonsChanged(ICursorPosition cursor, IEnumerable<SButton> pressed, IEnumerable<SButton> released, IEnumerable<SButton> held, InternalInput input) {
            var states = new List<KeyValuePair<SButton, SButtonState>>();
            foreach (var b in pressed) states.Add(new KeyValuePair<SButton, SButtonState>(b, SButtonState.Pressed));
            foreach (var b in held) states.Add(new KeyValuePair<SButton, SButtonState>(b, SButtonState.Held));
            foreach (var b in released) states.Add(new KeyValuePair<SButton, SButtonState>(b, SButtonState.Released));
            var snapshot = new SInputState(
                isDown: b => _input.IsDown(SButtonConverter.ToInternal(b)),
                isSuppressed: b => _input.IsSuppressed(SButtonConverter.ToInternal(b)),
                states: () => states);
            Raise(ButtonsChanged, new ButtonsChangedEventArgs(cursor, snapshot));
        }

        public void RaiseCursorMoved(ICursorPosition oldPosition, ICursorPosition newPosition)
            => Raise(CursorMoved, new CursorMovedEventArgs(oldPosition, newPosition));

        public void RaiseMouseWheelScrolled(ICursorPosition position, int oldValue, int newValue)
            => Raise(MouseWheelScrolled, new MouseWheelScrolledEventArgs(position, oldValue, newValue));
    }

    internal sealed class SmapiMultiplayerEvents : IMultiplayerEvents {
        public event EventHandler<PeerContextReceivedEventArgs>? PeerContextReceived;
        public event EventHandler<PeerConnectedEventArgs>? PeerConnected;
        public event EventHandler<ModMessageReceivedEventArgs>? ModMessageReceived;
        public event EventHandler<PeerDisconnectedEventArgs>? PeerDisconnected;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaisePeerConnected(IMultiplayerPeer peer)
            => Raise(PeerConnected, new PeerConnectedEventArgs(peer));
        public void RaisePeerDisconnected(IMultiplayerPeer peer)
            => Raise(PeerDisconnected, new PeerDisconnectedEventArgs(peer));
        public void RaiseModMessageReceived(long fromPlayerId, string fromModId, string type, string json)
            => Raise(ModMessageReceived, new ModMessageReceivedEventArgs(fromPlayerId, fromModId, type, json));
    }

    internal sealed class SmapiContentEvents : IContentEvents {
        public event EventHandler<AssetRequestedEventArgs>? AssetRequested;
        public event EventHandler<AssetsInvalidatedEventArgs>? AssetsInvalidated;
        public event EventHandler<AssetReadyEventArgs>? AssetReady;
        public event EventHandler<LocaleChangedEventArgs>? LocaleChanged;
    }

    internal sealed class SmapiSpecializedEvents : ISpecializedEvents {
        public event EventHandler<LoadStageChangedEventArgs>? LoadStageChanged;
        public event EventHandler<UnvalidatedUpdateTickingEventArgs>? UnvalidatedUpdateTicking;
        public event EventHandler<UnvalidatedUpdateTickedEventArgs>? UnvalidatedUpdateTicked;

        private static void Raise<T>(EventHandler<T>? handler, T args) {
            if (handler == null) return;
            foreach (EventHandler<T> sub in handler.GetInvocationList()) {
                try { sub(null, args); } catch { }
            }
        }

        public void RaiseUpdateTicking() => Raise(UnvalidatedUpdateTicking, new UnvalidatedUpdateTickingEventArgs());
        public void RaiseUpdateTicked() => Raise(UnvalidatedUpdateTicked, new UnvalidatedUpdateTickedEventArgs());
    }
}
