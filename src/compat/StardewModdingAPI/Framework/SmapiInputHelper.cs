using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Framework.Input;
using StardewModdingAPI.Utilities;
using InternalInputHelper = SwitchSMAPI.Framework.Input.InputHelper;
using InternalSButton    = SwitchSMAPI.Framework.Events.SButton;
using InternalCursor     = SwitchSMAPI.Framework.Events.ICursorPosition;

namespace StardewModdingAPI.Framework {

    /// <summary>Converts between the internal button enum and the SMAPI-compatible SButton.</summary>
    internal static class SButtonConverter {
        private static readonly Dictionary<InternalSButton, SButton> s_toCompat = new() {
            { InternalSButton.ControllerA,             SButton.ControllerA             },
            { InternalSButton.ControllerB,             SButton.ControllerB             },
            { InternalSButton.ControllerX,             SButton.ControllerX             },
            { InternalSButton.ControllerY,             SButton.ControllerY             },
            { InternalSButton.ControllerBack,          SButton.ControllerBack          },
            { InternalSButton.ControllerStart,         SButton.ControllerStart         },
            { InternalSButton.ControllerLeftTrigger,   SButton.LeftTrigger             },
            { InternalSButton.ControllerRightTrigger,  SButton.RightTrigger            },
            { InternalSButton.ControllerLeftShoulder,  SButton.LeftShoulder            },
            { InternalSButton.ControllerRightShoulder, SButton.RightShoulder           },
            { InternalSButton.ControllerDPadLeft,      SButton.DPadLeft                },
            { InternalSButton.ControllerDPadRight,     SButton.DPadRight               },
            { InternalSButton.ControllerDPadUp,        SButton.DPadUp                  },
            { InternalSButton.ControllerDPadDown,      SButton.DPadDown                },
            { InternalSButton.ControllerLeftStick,     SButton.LeftStick               },
            { InternalSButton.ControllerRightStick,    SButton.RightStick              },
            { InternalSButton.MouseLeft,               SButton.MouseLeft               },
            { InternalSButton.MouseRight,              SButton.MouseRight              },
            { InternalSButton.MouseMiddle,             SButton.MouseMiddle             },
            { InternalSButton.MouseX1,                 SButton.MouseX1                 },
            { InternalSButton.MouseX2,                 SButton.MouseX2                 },
        };

        private static readonly Dictionary<SButton, InternalSButton> s_toInternal = new();

        static SButtonConverter() {
            foreach (var kvp in s_toCompat)
                s_toInternal[kvp.Value] = kvp.Key;
        }

        public static SButton ToCompat(InternalSButton button) {
            if (s_toCompat.TryGetValue(button, out SButton result)) return result;
            int value = (int)button;
            // Keyboard/mouse keys share the same numeric values in both enums.
            if (value > 0 && value < 0x2000) return (SButton)value;
            return SButton.None;
        }

        public static InternalSButton ToInternal(SButton button) {
            if (s_toInternal.TryGetValue(button, out InternalSButton result)) return result;
            int value = (int)button;
            if (value > 0 && value < 0x2000) return (InternalSButton)value;
            return InternalSButton.None;
        }
    }

    /// <summary>Bridges upstream <see cref="IInputHelper"/> to the internal input helper.</summary>
    internal sealed class SmapiInputHelper : IInputHelper {
        private readonly InternalInputHelper _inner;
        public string ModID { get; }

        public SmapiInputHelper(InternalInputHelper inner, string modId = "") {
            _inner = inner;
            ModID = modId;
            SGame.InputStateProvider = GetState;
        }

        public ICursorPosition GetCursorPosition() => new CursorAdapter(_inner.GetCursorPosition());

        public bool IsDown(SButton button)
            => _inner.IsDown(SButtonConverter.ToInternal(button));

        public bool IsSuppressed(SButton button)
            => _inner.IsSuppressed(SButtonConverter.ToInternal(button));

        public void Press(SButton button) {
            // Synthetic input injection isn't available on the Switch shim.
        }

        public void Suppress(SButton button)
            => _inner.Suppress(SButtonConverter.ToInternal(button));

        public void SuppressScrollWheel() { }

        public void SuppressActiveKeybinds(KeybindList keybindList) {
            if (keybindList == null) return;
            foreach (Keybind keybind in keybindList.Keybinds) {
                if (keybind == null || !keybind.GetState().IsDown()) continue;
                foreach (SButton button in keybind.Buttons)
                    Suppress(button);
            }
        }

        public SButtonState GetState(SButton button) {
            InternalSButton internalButton = SButtonConverter.ToInternal(button);
            if (internalButton == InternalSButton.None) return SButtonState.None;
            if (_inner.IsSuppressed(internalButton)) return SButtonState.None;

            bool isDown = _inner.IsDown(internalButton);
            if (!isDown) return SButtonState.None;
            return _inner.IsPressedThisTick(internalButton) ? SButtonState.Pressed : SButtonState.Held;
        }

        internal SInputState CreateSnapshot() =>
            new SInputState(
                isDown: b => IsDown(b),
                isSuppressed: b => IsSuppressed(b));

        private sealed class CursorAdapter : ICursorPosition {
            private readonly InternalCursor _inner;
            public CursorAdapter(InternalCursor inner) => _inner = inner;

            public Vector2 ScreenPixels   => _inner.ScreenPixels;
            public Vector2 Tile           => _inner.Tile;
            public Vector2 AbsolutePixels => _inner.AbsolutePixels;
            public Vector2 GrabTile       => _inner.Tile;
            public Vector2 GetScaledAbsolutePixels() => _inner.AbsolutePixels;
            public Vector2 GetScaledScreenPixels()   => _inner.ScreenPixels;

            public bool Equals(ICursorPosition? other) {
                if (other == null) return false;
                return ScreenPixels == other.ScreenPixels
                    && AbsolutePixels == other.AbsolutePixels
                    && Tile == other.Tile;
            }

            public override bool Equals(object? obj) => obj is ICursorPosition other && Equals(other);
            public override int GetHashCode() => ScreenPixels.GetHashCode() ^ AbsolutePixels.GetHashCode();
        }
    }
}
