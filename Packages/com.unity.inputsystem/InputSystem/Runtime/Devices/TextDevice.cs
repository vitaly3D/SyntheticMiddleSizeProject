using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;

namespace UnityEngine.InputSystem
{
    /// <summary>
    /// Text typed on a keyboard, from a device the backend creates beside the keyboard in the keyboard's composite.
    /// </summary>
    /// <remarks>
    /// Has no controls. Gives each character to the <see cref="Keyboard"/> of its composite, which raises
    /// <see cref="Keyboard.onTextInput"/> as for a <see cref="TextEvent"/> sent to the keyboard itself. Text is dropped
    /// when the composite has no keyboard, or its keyboard is disabled.
    /// In the editor, replayed text still reaches a keyboard disabled only by Game view focus loss.
    /// </remarks>
    // A byte of state, never written, as a device can't be built without a size.
    [InputControlLayout(stateFormat = "BYTE", hideInUI = true)]
    internal class TextDevice : InputDevice, ITextInputReceiver
    {
        internal const string kLayout = "Text";

        // Found again only when a device was added or removed, as the lookup walks every device. A revive renames its
        // whole composite, so a cached keyboard stays in the same composite as this device.
        private Keyboard m_Keyboard;
        private int m_KeyboardLookupVersion = -1;

        public void OnTextInput(char character)
        {
            var deviceSetVersion = InputSystem.s_Manager.m_DeviceSetVersion;
            if (m_KeyboardLookupVersion != deviceSetVersion)
            {
                this.TryGetDeviceInterface(out m_Keyboard);
                m_KeyboardLookupVersion = deviceSetVersion;
            }
            if (m_Keyboard != null && AcceptsText(m_Keyboard))
                m_Keyboard.OnTextInput(character);
        }

        private static bool AcceptsText(Keyboard keyboard)
        {
            #if UNITY_EDITOR
            // A replay reaches a keyboard disabled only by focus loss, as InputManager lets its own events through.
            if (keyboard.disabledWhileInBackground && InputSystem.s_Manager.isEditorEventPassthroughActive)
                return true;
            #endif
            return keyboard.enabled;
        }

        // The IME composition reaches the keyboard as an engine event instead.
        public void OnIMECompositionChanged(IMECompositionString compositionString)
        {
        }
    }
}
