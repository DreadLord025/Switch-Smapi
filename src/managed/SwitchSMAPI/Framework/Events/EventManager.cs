using System;
using SwitchSMAPI.Framework.Logging;

namespace SwitchSMAPI.Framework.Events {

    /// <summary>Owns all event groups and raises them for subscribed mods.</summary>
    public class EventManager : IModEvents {

        private readonly GameLoopEvents    _gameLoop;
        private readonly DisplayEvents     _display;
        private readonly WorldEvents       _world;
        private readonly PlayerEvents      _player;
        private readonly InputEvents       _input;
        private readonly MultiplayerEvents _multiplayer;

        public IGameLoopEvents    GameLoop    => _gameLoop;
        public IDisplayEvents     Display     => _display;
        public IWorldEvents       World       => _world;
        public IPlayerEvents      Player      => _player;
        public IInputEvents       Input       => _input;
        public IMultiplayerEvents Multiplayer => _multiplayer;

        public EventManager(IMonitor monitor) {
            _gameLoop    = new GameLoopEvents(monitor);
            _display     = new DisplayEvents(monitor);
            _world       = new WorldEvents(monitor);
            _player      = new PlayerEvents(monitor);
            _input       = new InputEvents(monitor);
            _multiplayer = new MultiplayerEvents(monitor);
        }

        public void RaiseGameLaunched()    => _gameLoop.RaiseGameLaunched();
        public void RaiseReturnedToTitle() => _gameLoop.RaiseReturnedToTitle();
        public void RaiseUpdateTicking(uint ticks) => _gameLoop.RaiseUpdateTicking(ticks);
        public void RaiseUpdateTicked(uint ticks)  => _gameLoop.RaiseUpdateTicked(ticks);
        public void RaiseSaveCreating()    => _gameLoop.RaiseSaveCreating();
        public void RaiseSaveCreated()     => _gameLoop.RaiseSaveCreated();
        public void RaiseSaving()          => _gameLoop.RaiseSaving();
        public void RaiseSaved()           => _gameLoop.RaiseSaved();
        public void RaiseSaveLoaded()      => _gameLoop.RaiseSaveLoaded();
        public void RaiseDayStarted()      => _gameLoop.RaiseDayStarted();
        public void RaiseDayEnding()       => _gameLoop.RaiseDayEnding();
        public void RaiseTimeChanged(int oldTime, int newTime) => _gameLoop.RaiseTimeChanged(oldTime, newTime);
        public void RaiseMenuChanged(object? oldMenu, object? newMenu) => _display.RaiseMenuChanged(oldMenu, newMenu);
        public void RaiseRendering()             => _display.RaiseRendering();
        public void RaiseRendered()              => _display.RaiseRendered();
        public void RaiseRenderingHud()          => _display.RaiseRenderingHud();
        public void RaiseRenderedHud()           => _display.RaiseRenderedHud();
        public void RaiseRenderingWorld()        => _display.RaiseRenderingWorld();
        public void RaiseRenderedWorld()         => _display.RaiseRenderedWorld();
        public void RaiseRenderingActiveMenu()   => _display.RaiseRenderingActiveMenu();
        public void RaiseRenderedActiveMenu()    => _display.RaiseRenderedActiveMenu();
        public void RaiseWindowResized(Microsoft.Xna.Framework.Point oldSize, Microsoft.Xna.Framework.Point newSize)
            => _display.RaiseWindowResized(oldSize, newSize);
        public void RaiseLocationListChanged(System.Collections.Generic.IEnumerable<object> added,
                                             System.Collections.Generic.IEnumerable<object> removed)
            => _world.RaiseLocationListChanged(added, removed);
        public void RaisePlayerWarped(object player, object from, object to)
            => _player.RaiseWarped(player, from, to);
        public void RaiseButtonPressed(SButton button, ICursorPosition cursor)
            => _input.RaiseButtonPressed(button, cursor);
        public void RaiseButtonReleased(SButton button, ICursorPosition cursor)
            => _input.RaiseButtonReleased(button, cursor);
        public void RaisePeerConnected(IMultiplayerPeer peer) => _multiplayer.RaisePeerConnected(peer);
        public void RaisePeerDisconnected(IMultiplayerPeer peer) => _multiplayer.RaisePeerDisconnected(peer);
        public void RaiseModMessageReceived(long fromID, string fromMod, string type, string json)
            => _multiplayer.RaiseModMessageReceived(fromID, fromMod, type, json);
    }

    // ── Concrete event group classes ──────────────────────────────────────────

    internal abstract class EventGroupBase {
        protected readonly IMonitor _monitor;
        protected EventGroupBase(IMonitor monitor) { _monitor = monitor; }

        /// <summary>Invoke every subscriber, isolating mod exceptions.</summary>
        protected void Raise<TArgs>(EventHandler<TArgs>? handler, TArgs args, string name)
            where TArgs : EventArgs
        {
            if (handler == null) return;
            Delegate[] subscribers = handler.GetInvocationList();
            for (int i = 0; i < subscribers.Length; ++i) {
                try { ((EventHandler<TArgs>)subscribers[i]).Invoke(null, args); }
                catch (Exception ex) { _monitor.Log($"Mod threw exception in {name}: {ex}", LogLevel.Error); }
            }
        }
    }

    internal class GameLoopEvents : EventGroupBase, IGameLoopEvents {
        public GameLoopEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<GameLaunchedEventArgs>?          GameLaunched;
        public event EventHandler<UpdateTickingEventArgs>?          UpdateTicking;
        public event EventHandler<UpdateTickedEventArgs>?           UpdateTicked;
        public event EventHandler<OneSecondUpdateTickingEventArgs>?  OneSecondUpdateTicking;
        public event EventHandler<OneSecondUpdateTickedEventArgs>?   OneSecondUpdateTicked;
        public event EventHandler<SaveCreatingEventArgs>?           SaveCreating;
        public event EventHandler<SaveCreatedEventArgs>?            SaveCreated;
        public event EventHandler<SavingEventArgs>?                 Saving;
        public event EventHandler<SavedEventArgs>?                  Saved;
        public event EventHandler<SaveLoadedEventArgs>?             SaveLoaded;
        public event EventHandler<DayStartedEventArgs>?             DayStarted;
        public event EventHandler<DayEndingEventArgs>?              DayEnding;
        public event EventHandler<TimeChangedEventArgs>?            TimeChanged;
        public event EventHandler<ReturnedToTitleEventArgs>?        ReturnedToTitle;

        // Construct event args only when somebody is listening (these fire every tick).
        public void RaiseGameLaunched()    { if (GameLaunched    != null) Raise(GameLaunched,    new GameLaunchedEventArgs(),    nameof(GameLaunched)); }
        public void RaiseReturnedToTitle() { if (ReturnedToTitle != null) Raise(ReturnedToTitle, new ReturnedToTitleEventArgs(), nameof(ReturnedToTitle)); }
        public void RaiseSaveCreating()    { if (SaveCreating    != null) Raise(SaveCreating,    new SaveCreatingEventArgs(),    nameof(SaveCreating)); }
        public void RaiseSaveCreated()     { if (SaveCreated     != null) Raise(SaveCreated,     new SaveCreatedEventArgs(),     nameof(SaveCreated)); }
        public void RaiseSaving()          { if (Saving          != null) Raise(Saving,          new SavingEventArgs(),          nameof(Saving)); }
        public void RaiseSaved()           { if (Saved           != null) Raise(Saved,           new SavedEventArgs(),           nameof(Saved)); }
        public void RaiseSaveLoaded()      { if (SaveLoaded      != null) Raise(SaveLoaded,      new SaveLoadedEventArgs(),      nameof(SaveLoaded)); }
        public void RaiseDayStarted()      { if (DayStarted      != null) Raise(DayStarted,      new DayStartedEventArgs(),      nameof(DayStarted)); }
        public void RaiseDayEnding()       { if (DayEnding       != null) Raise(DayEnding,       new DayEndingEventArgs(),       nameof(DayEnding)); }

        public void RaiseUpdateTicking(uint ticks) {
            if (UpdateTicking != null)
                Raise(UpdateTicking, new UpdateTickingEventArgs(ticks), nameof(UpdateTicking));
            if (ticks > 0 && ticks % 60 == 0 && OneSecondUpdateTicking != null)
                Raise(OneSecondUpdateTicking, new OneSecondUpdateTickingEventArgs(ticks), nameof(OneSecondUpdateTicking));
        }

        public void RaiseUpdateTicked(uint ticks) {
            if (UpdateTicked != null)
                Raise(UpdateTicked, new UpdateTickedEventArgs(ticks), nameof(UpdateTicked));
            if (ticks > 0 && ticks % 60 == 0 && OneSecondUpdateTicked != null)
                Raise(OneSecondUpdateTicked, new OneSecondUpdateTickedEventArgs(ticks), nameof(OneSecondUpdateTicked));
        }

        public void RaiseTimeChanged(int oldTime, int newTime) {
            if (TimeChanged != null)
                Raise(TimeChanged, new TimeChangedEventArgs(oldTime, newTime), nameof(TimeChanged));
        }
    }

    internal class DisplayEvents : EventGroupBase, IDisplayEvents {
        public DisplayEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<MenuChangedEventArgs>?          MenuChanged;
        public event EventHandler<RenderingEventArgs>?            Rendering;
        public event EventHandler<RenderedEventArgs>?             Rendered;
        public event EventHandler<RenderingHudEventArgs>?         RenderingHud;
        public event EventHandler<RenderedHudEventArgs>?          RenderedHud;
        public event EventHandler<RenderingWorldEventArgs>?       RenderingWorld;
        public event EventHandler<RenderedWorldEventArgs>?        RenderedWorld;
        public event EventHandler<RenderingActiveMenuEventArgs>?  RenderingActiveMenu;
        public event EventHandler<RenderedActiveMenuEventArgs>?   RenderedActiveMenu;
        public event EventHandler<WindowResizedEventArgs>?        WindowResized;

        public void RaiseMenuChanged(object? oldMenu, object? newMenu) {
            if (MenuChanged != null) Raise(MenuChanged, new MenuChangedEventArgs(oldMenu, newMenu), nameof(MenuChanged));
        }
        public void RaiseRendering()           { if (Rendering           != null) Raise(Rendering,           new RenderingEventArgs(),           nameof(Rendering)); }
        public void RaiseRendered()            { if (Rendered            != null) Raise(Rendered,            new RenderedEventArgs(),            nameof(Rendered)); }
        public void RaiseRenderingHud()        { if (RenderingHud        != null) Raise(RenderingHud,        new RenderingHudEventArgs(),        nameof(RenderingHud)); }
        public void RaiseRenderedHud()         { if (RenderedHud         != null) Raise(RenderedHud,         new RenderedHudEventArgs(),         nameof(RenderedHud)); }
        public void RaiseRenderingWorld()      { if (RenderingWorld      != null) Raise(RenderingWorld,      new RenderingWorldEventArgs(),      nameof(RenderingWorld)); }
        public void RaiseRenderedWorld()       { if (RenderedWorld       != null) Raise(RenderedWorld,       new RenderedWorldEventArgs(),       nameof(RenderedWorld)); }
        public void RaiseRenderingActiveMenu() { if (RenderingActiveMenu != null) Raise(RenderingActiveMenu, new RenderingActiveMenuEventArgs(), nameof(RenderingActiveMenu)); }
        public void RaiseRenderedActiveMenu()  { if (RenderedActiveMenu  != null) Raise(RenderedActiveMenu,  new RenderedActiveMenuEventArgs(),  nameof(RenderedActiveMenu)); }
        public void RaiseWindowResized(Microsoft.Xna.Framework.Point oldSize, Microsoft.Xna.Framework.Point newSize) {
            if (WindowResized != null) Raise(WindowResized, new WindowResizedEventArgs(oldSize, newSize), nameof(WindowResized));
        }
    }

    internal class WorldEvents : EventGroupBase, IWorldEvents {
        public WorldEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<LocationListChangedEventArgs>?          LocationListChanged;
        public event EventHandler<NpcListChangedEventArgs>?               NpcListChanged;
        public event EventHandler<ObjectListChangedEventArgs>?            ObjectListChanged;
        public event EventHandler<ChestInventoryChangedEventArgs>?        ChestInventoryChanged;
        public event EventHandler<TerrainFeatureListChangedEventArgs>?    TerrainFeatureListChanged;
        public event EventHandler<FurnitureListChangedEventArgs>?         FurnitureListChanged;
        public event EventHandler<DebrisListChangedEventArgs>?            DebrisListChanged;
        public event EventHandler<LargeTerrainFeatureListChangedEventArgs>? LargeTerrainFeatureListChanged;
        public event EventHandler<BuildingListChangedEventArgs>?          BuildingListChanged;

        public void RaiseLocationListChanged(System.Collections.Generic.IEnumerable<object> added,
                                             System.Collections.Generic.IEnumerable<object> removed) {
            if (LocationListChanged != null)
                Raise(LocationListChanged, new LocationListChangedEventArgs(added, removed), nameof(LocationListChanged));
        }
    }

    internal class PlayerEvents : EventGroupBase, IPlayerEvents {
        public PlayerEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<InventoryChangedEventArgs>? InventoryChanged;
        public event EventHandler<LevelChangedEventArgs>?     LevelChanged;
        public event EventHandler<WarpedEventArgs>?           Warped;

        public void RaiseWarped(object player, object from, object to) {
            if (Warped != null) Raise(Warped, new WarpedEventArgs(player, from, to), nameof(Warped));
        }
    }

    internal class InputEvents : EventGroupBase, IInputEvents {
        public InputEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<ButtonPressedEventArgs>?      ButtonPressed;
        public event EventHandler<ButtonReleasedEventArgs>?     ButtonReleased;
        public event EventHandler<ButtonsChangedEventArgs>?     ButtonsChanged;
        public event EventHandler<CursorMovedEventArgs>?        CursorMoved;
        public event EventHandler<MouseWheelScrolledEventArgs>? MouseWheelScrolled;

        public void RaiseButtonPressed(SButton b, ICursorPosition c) {
            if (ButtonPressed != null) Raise(ButtonPressed, new ButtonPressedEventArgs(b, c), nameof(ButtonPressed));
        }
        public void RaiseButtonReleased(SButton b, ICursorPosition c) {
            if (ButtonReleased != null) Raise(ButtonReleased, new ButtonReleasedEventArgs(b, c), nameof(ButtonReleased));
        }
    }

    internal class MultiplayerEvents : EventGroupBase, IMultiplayerEvents {
        public MultiplayerEvents(IMonitor monitor) : base(monitor) { }

        public event EventHandler<PeerConnectedEventArgs>?      PeerConnected;
        public event EventHandler<PeerDisconnectedEventArgs>?   PeerDisconnected;
        public event EventHandler<ModMessageReceivedEventArgs>? ModMessageReceived;

        public void RaisePeerConnected(IMultiplayerPeer p) {
            if (PeerConnected != null) Raise(PeerConnected, new PeerConnectedEventArgs(p), nameof(PeerConnected));
        }
        public void RaisePeerDisconnected(IMultiplayerPeer p) {
            if (PeerDisconnected != null) Raise(PeerDisconnected, new PeerDisconnectedEventArgs(p), nameof(PeerDisconnected));
        }
        public void RaiseModMessageReceived(long id, string mod, string type, string json) {
            if (ModMessageReceived != null) Raise(ModMessageReceived, new ModMessageReceivedEventArgs(id, mod, type, json), nameof(ModMessageReceived));
        }
    }
}
