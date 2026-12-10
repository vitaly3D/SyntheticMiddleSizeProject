using System;
using UnityEngine.InputSystem;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.InputSystem.Editor;
#endif
using UnityEngine.InputSystem.Utilities;

namespace UnityEngine.InputSystem
{
    // ISX-1860 - #ifdef out code reload specific functionality from CoreCLR
#if UNITY_EDITOR
    /// <summary>
    /// A hidden, internal object we put in the editor to bundle input system state
    /// and help us survive code reloads.
    /// </summary>
    /// <remarks>
    /// Player doesn't need this stuff because there's no code reloads to survive, and
    /// also doesn't have code reloads.
    /// </remarks>
    internal class InputSystemStateManager : ScriptableObject
    {
        /// <summary>
        /// References the "core" input state that must survive code reloads.
        /// </summary>
        [SerializeField] public InputSystemState systemState;

        /// <summary>
        /// Triggers Editor restart when enabling NewInput back-ends.
        /// </summary>
        [SerializeField] public bool newInputBackendsCheckedAsEnabled;

        /// <summary>
        /// Saves and restores InputSettings across code reloads
        /// </summary>
        /// <remarks>
        /// InputSettings are serialized to JSON which this string holds.
        /// </remarks>
        [SerializeField] public string settings;

        /// <summary>
        /// Timestamp retrieved from InputRuntime.currentTime when exiting EditMode.
        /// </summary>
        /// <remarks>
        /// All input events occurring between exiting EditMode and entering PlayMode are discarded.
        /// </remarks>
        [SerializeField] public double exitEditModeTime;

        /// <summary>
        /// Timestamp retrieved from InputRuntime.currentTime when entering PlayMode.
        /// </summary>
        /// <remarks>
        /// All input events occurring between exiting EditMode and entering PlayMode are discarded.
        /// </remarks>
        [SerializeField] public double enterPlayModeTime;

        /// <summary>
        /// How far the Editor has got in a round trip from Edit mode to Play mode and back.
        /// </summary>
        /// <remarks>
        /// The play mode lifecycle callbacks also run around code reloads and when the Editor starts or quits,
        /// so this records which of them belong to an actual round trip. It is serialized because entering
        /// Play mode can reload the domain between exiting Edit mode and entering Play mode.
        /// </remarks>
        [SerializeField] public PlayModeTransition playModeTransition;

        public enum PlayModeTransition
        {
            /// <summary>In Edit mode, or never left it for Play mode.</summary>
            None,

            /// <summary>Exited Edit mode to enter Play mode, which hasn't finished entering yet (or failed to).</summary>
            ExitedEditMode,

            /// <summary>Entered Play mode and loaded the first scene, and hasn't started exiting yet.</summary>
            EnteredPlayMode,

            /// <summary>Started exiting Play mode, and hasn't returned to Edit mode yet.</summary>
            ExitingPlayMode,
        }

        /// <summary>
        /// Captures the current Input System state into <see cref="systemState"/> so that it is serialized
        /// with this object across a code reload.
        /// </summary>
        public void SaveState()
        {
            if (InputSystem.s_Manager != null)
            {
                systemState.manager = InputSystem.s_Manager;
                systemState.managerState = InputSystem.s_Manager.SaveState();
            }

            if (InputSystem.s_Remote != null)
            {
                systemState.remote = InputSystem.s_Remote;
                systemState.remotingState = InputSystem.s_Remote.SaveState();
            }

            systemState.remoteConnection = InputSystem.remoteConnection;
            systemState.userSettings = InputEditorUserSettings.s_Settings;
        }
    }
#endif // UNITY_EDITOR
}
