using System;
using System.Diagnostics;

#if STARDEWMAPI_NX_LOADING_PROGRESS
using StardewMAPI.Nx.ModContent;
#endif

namespace StardewModdingAPI.Hosting;

/// <summary>
/// StardewMAPI-nx bridge from the no-JIT SMAPI host into the in-game loading screen
/// (<c>StardewMAPI.Nx.ModContent.LoadingScreen</c>). The reference is wired up by the
/// Switch build (stage_bake passes <c>-p:StardewMapiModContentPath=...</c>); desktop
/// and CI builds compile the no-op fallbacks. Every call is best-effort: a failure in
/// the cosmetic loading screen must never break mod loading.
/// </summary>
internal static class LoadingProgress
{
#if STARDEWMAPI_NX_LOADING_PROGRESS
    /// <summary>Cached value of <see cref="LoadingScreen.IsActive"/> for hot event raises.</summary>
    private static bool CachedActive;

    /// <summary>The next <see cref="Stopwatch"/> timestamp at which an inactive cache is refreshed.</summary>
    private static long NextActiveCheck;
#endif

    public static bool Active
    {
        get
        {
#if STARDEWMAPI_NX_LOADING_PROGRESS
            try
            {
                return LoadingScreen.IsActive;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }
    }

    /// <summary>Get whether the loading screen is active, cached for hot paths: when active it rechecks on every call, when inactive it rechecks at most every 250 ms.</summary>
    public static bool ActiveCached
    {
        get
        {
#if STARDEWMAPI_NX_LOADING_PROGRESS
            if (CachedActive)
            {
                CachedActive = Active;
                NextActiveCheck = 0;
                return CachedActive;
            }

            long now = Stopwatch.GetTimestamp();
            if (now >= NextActiveCheck)
            {
                CachedActive = Active;
                NextActiveCheck = now + (Stopwatch.Frequency / 4);
            }
            return CachedActive;
#else
            return false;
#endif
        }
    }

    public static void Stage(string title, string subtitle)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Stage(title, subtitle);
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    public static void Progress(string label, int done, int total, double min, double max)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Progress(label, done, total, min, max);
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    public static void Tick(string label)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Tick(label);
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    public static void AssetLoading(string assetName)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.AssetLoading(assetName);
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    /// <summary>Start a loading-screen session (if a device is available) and draw its first frame.</summary>
    public static void Show(Microsoft.Xna.Framework.Graphics.GraphicsDevice? device, string title, string subtitle)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Show(device, title, subtitle);
        }
        catch
        {
            // cosmetic only
        }
#else
        _ = device;
        _ = title;
        _ = subtitle;
#endif
    }

    /// <summary>Pin the active loading session open across normal game draws (balanced with <see cref="Release"/>).</summary>
    public static void Hold()
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Hold();
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    /// <summary>Release a hold created by <see cref="Hold"/>.</summary>
    public static void Release()
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.Release();
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    public static void ShowFatal(Microsoft.Xna.Framework.Graphics.GraphicsDevice? device, string title, string message)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            LoadingScreen.ShowFatal(device, title, message);
        }
        catch
        {
            // cosmetic only
        }
#else
        _ = device;
        _ = title;
        _ = message;
#endif
    }

    public static void Event(string eventName, int done, int total, string? modName)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            // hot path: called once per event handler per event raise; skip before building the label string
            // when no loading session is active (the normal gameplay case).
            if (!LoadingScreen.IsActive)
                return;
            string label = string.IsNullOrEmpty(modName)
                ? "GAME EVENT " + eventName
                : eventName + " " + modName;
            LoadingScreen.Progress(label, done, total, 0.50, 0.96);
        }
        catch
        {
            // cosmetic only
        }
#endif
    }
}
