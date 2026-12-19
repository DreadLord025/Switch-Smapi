using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StardewModdingAPI.Events;

namespace StardewModdingAPI {

    /// <summary>Log severity levels (identical numeric values to SMAPI/ConsoleLogLevel).</summary>
    public enum LogLevel {
        Trace = 0,
        Debug = 1,
        Info  = 2,
        Warn  = 3,
        Error = 4,
        Alert = 5
    }

    /// <summary>Platform identifiers matching SMAPI, plus the Switch port.</summary>
    public enum GamePlatform {
        Android = 0,
        Linux   = 1,
        Mac     = 2,
        Windows = 3,
        Switch  = 4
    }
}

namespace StardewModdingAPI.Framework {

    /// <summary>Shared tick counter read by the upstream event args classes.</summary>
    internal static class SCore {
        internal static uint TicksElapsed { get; set; }
    }

    /// <summary>Minimal subset of SMAPI's internal mod metadata used by the public API.</summary>
    internal interface IModMetadata : IModInfo {
        IMod? Mod { get; }
    }

    internal sealed class SimpleModMetadata : IModMetadata {
        public IManifest Manifest { get; }
        public bool IsContentPack => false;
        public IMod? Mod { get; }
        public SimpleModMetadata(IManifest manifest, IMod? mod) { Manifest = manifest; Mod = mod; }
    }

    /// <summary>Access point for keybind state queries.</summary>
    internal static class SGame {
        internal static Func<SButton, SButtonState>? InputStateProvider;
        internal static SButtonState GetInputState(SButton button)
            => SGame.InputStateProvider?.Invoke(button) ?? SButtonState.None;
    }

    internal sealed class Translator {
        public ShimTranslation Get(string key, object? tokens = null) => new ShimTranslation();
    }

    internal sealed class ShimTranslation {
        public string Default(string fallback) => fallback;
    }
}

namespace StardewModdingAPI.Framework.Input {

    /// <summary>Input state snapshot handed to the public input event args.</summary>
    internal sealed class SInputState {
        private readonly Func<SButton, bool> _isDown;
        private readonly Func<SButton, bool> _isSuppressed;
        private readonly Func<IEnumerable<KeyValuePair<SButton, SButtonState>>>? _states;

        public SInputState(
            Func<SButton, bool> isDown,
            Func<SButton, bool> isSuppressed,
            Func<IEnumerable<KeyValuePair<SButton, SButtonState>>>? states = null)
        {
            _isDown = isDown;
            _isSuppressed = isSuppressed;
            _states = states;
        }

        public IEnumerable<KeyValuePair<SButton, SButtonState>> ButtonStates
            => _states?.Invoke() ?? Enumerable.Empty<KeyValuePair<SButton, SButtonState>>();

        public bool IsDown(SButton button) => _isDown(button);
        public bool IsSuppressed(SButton button) => _isSuppressed(button);
    }
}

namespace StardewModdingAPI.Framework.Content {
    internal sealed record AssetLoadOperation(
        IModMetadata Mod,
        IModMetadata? OnBehalfOf,
        AssetLoadPriority Priority,
        Func<IAssetInfo, object> GetData);

    internal sealed record AssetEditOperation(
        IModMetadata Mod,
        AssetEditPriority Priority,
        IModMetadata? OnBehalfOf,
        Action<IAssetData> ApplyEdit);
}

namespace StardewModdingAPI.Framework.Logging {

    /// <summary>Interpolated string handler for <see cref="IMonitor.VerboseLog(ref VerboseLogStringHandler)"/>.</summary>
    [System.Runtime.CompilerServices.InterpolatedStringHandler]
    public ref struct VerboseLogStringHandler {
        private readonly bool _enabled;
        private StringBuilder? _builder;

        public VerboseLogStringHandler(int literalLength, int formattedCount, IMonitor monitor, out bool isValid) {
            isValid = monitor.IsVerbose;
            _enabled = isValid;
            _builder = isValid ? new StringBuilder(literalLength + formattedCount * 8) : null;
        }

        public void AppendLiteral(string literal) {
            if (_enabled) _builder!.Append(literal);
        }

        public void AppendFormatted<T>(T value) {
            if (_enabled) _builder!.Append(value?.ToString());
        }

        public void AppendFormatted<T>(T value, string? format) {
            if (!_enabled) return;
            if (value is IFormattable formattable) _builder!.Append(formattable.ToString(format, null));
            else _builder!.Append(value?.ToString());
        }

        public void AppendFormatted<T>(T value, int alignment) {
            if (_enabled) _builder!.Append(value?.ToString());
        }

        public void AppendFormatted<T>(T value, int alignment, string? format) {
            if (!_enabled) return;
            if (value is IFormattable formattable) _builder!.Append(formattable.ToString(format, null));
            else _builder!.Append(value?.ToString());
        }

        public void AppendFormatted(string? value) {
            if (_enabled) _builder!.Append(value);
        }

        public void AppendFormatted(object? value, int alignment = 0, string? format = null) {
            if (_enabled) _builder!.Append(value?.ToString());
        }

        public override string ToString() => _builder?.ToString() ?? string.Empty;
    }
}

namespace StardewModdingAPI.Framework.Networking {
    internal sealed class ModMessageModel {
        public long FromPlayerId { get; set; }
        public string FromModId { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public JToken Data { get; set; } = JValue.CreateNull();
    }
}

namespace StardewModdingAPI.Toolkit.Serialization {
    public sealed class JsonHelper {
        private static readonly JsonSerializer Serializer = JsonSerializer.CreateDefault();
        public JsonSerializer GetSerializer() => Serializer;
    }
}

namespace StardewModdingAPI.Events {
    using StardewModdingAPI.Framework.Networking;
    using StardewModdingAPI.Toolkit.Serialization;

    public class AssetsInvalidatedEventArgs : EventArgs {
        public IReadOnlySet<IAssetName> Names { get; }
        public IReadOnlySet<IAssetName> NamesWithoutLocale { get; }

        internal AssetsInvalidatedEventArgs(IEnumerable<IAssetName> names, IEnumerable<IAssetName> namesWithoutLocale) {
            Names = new ReadOnlySet<IAssetName>(names);
            NamesWithoutLocale = new ReadOnlySet<IAssetName>(namesWithoutLocale);
        }
    }

    public class ModMessageReceivedEventArgs : EventArgs {
        private readonly ModMessageModel Message;
        private readonly JsonHelper JsonHelper;

        public long FromPlayerID => Message.FromPlayerId;
        public string FromModID => Message.FromModId;
        public string Type => Message.Type;

        internal ModMessageReceivedEventArgs(long fromPlayerId, string fromModId, string type, string json) {
            Message = new ModMessageModel {
                FromPlayerId = fromPlayerId,
                FromModId = fromModId,
                Type = type,
                Data = string.IsNullOrWhiteSpace(json) ? JValue.CreateNull() : JToken.Parse(json)
            };
            JsonHelper = new JsonHelper();
        }

        public TModel ReadAs<TModel>() where TModel : notnull {
            return Message.Data.ToObject<TModel>(JsonHelper.GetSerializer())
                ?? throw new InvalidOperationException($"Can't read empty mod message data as a {typeof(TModel).FullName} value.");
        }
    }
}
