using System;

#if STARDEWMAPI_NX_LOADING_PROGRESS
using StardewMAPI.Nx.ModContent;
#endif

namespace StardewModdingAPI.Hosting;

/// <summary>
/// StardewMAPI-nx bridge from SMAPI into the non-blocking in-game toast overlay
/// (<c>StardewMAPI.Nx.ModContent.ToastOverlay</c>). Wired by the Switch build
/// (<c>stage_bake</c> passes <c>-p:StardewMapiModContentPath=...</c>); desktop and CI
/// builds compile the no-op fallbacks. Every call is best-effort and never throws.
/// </summary>
internal static class ErrorOverlayBridge
{
    /// <summary>Queue a non-blocking toast (full details must already be written to the log by the caller).</summary>
    /// <param name="title">Short ASCII-safe title (e.g. "Save failed").</param>
    /// <param name="message">Short summary; non-ASCII text is transliterated or replaced with '?' in the toast.</param>
    /// <param name="isError"><see langword="true"/> for an error (red), <see langword="false"/> for a warning (amber).</param>
    /// <param name="durationMs">Total lifetime including fade-out (default 10 s).</param>
    public static void Notify(string title, string message, bool isError = true, int durationMs = 10_000)
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            ToastOverlay.Notify(title, message, isError, durationMs);
        }
        catch
        {
            // cosmetic only: a toast failure must never break error handling
        }
#else
        _ = title;
        _ = message;
        _ = isError;
        _ = durationMs;
#endif
    }

    /// <summary>Queue an error toast with the first line of <paramref name="message"/>; the caller keeps the full details in the log.</summary>
    public static void NotifyError(string title, string? message, int durationMs = 10_000)
    {
        Notify(title, FirstLine(message), isError: true, durationMs);
    }

    /// <summary>Queue a warning toast with the first line of <paramref name="message"/>.</summary>
    public static void NotifyWarning(string title, string? message, int durationMs = 10_000)
    {
        Notify(title, FirstLine(message), isError: false, durationMs);
    }

    /// <summary>Clear all queued toasts (e.g. when deliberately returning to the title screen / new game).</summary>
    public static void DismissAll()
    {
#if STARDEWMAPI_NX_LOADING_PROGRESS
        try
        {
            ToastOverlay.DismissAll();
        }
        catch
        {
            // cosmetic only
        }
#endif
    }

    /// <summary>Get the first non-empty line of a possibly multi-line log message, trimmed to a toast-sized summary.</summary>
    public static string FirstLine(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "";

        string text = message!.Replace("\r", "");
        int newline = text.IndexOf('\n');
        if (newline >= 0)
            text = text.Substring(0, newline);

        text = text.Trim();
        // Skip generic prefixes like "Technical details:" on the first line if a more useful line follows.
        if (text.EndsWith(":", StringComparison.Ordinal) && newline >= 0)
        {
            string rest = message!.Replace("\r", "").Substring(newline + 1).Trim();
            int next = rest.IndexOf('\n');
            if (next >= 0)
                rest = rest.Substring(0, next);
            if (rest.Length > 0)
                text = rest.Trim();
        }

        return text.Length > 180 ? text.Substring(0, 177).TrimEnd() + "..." : text;
    }
}
