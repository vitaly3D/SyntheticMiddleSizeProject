#if UNITY_EDITOR

using System;
using UnityEditor;
using UnityEditor.Scripting.LifecycleManagement;
using UnityEngine.Serialization;

namespace UnityEngine.InputSystem.Editor
{
    [UnityEngine.Analytics.AnalyticInfo(eventName: kEventName, maxEventsPerHour: kMaxEventsPerHour,
        maxNumberOfElements: kMaxNumberOfElements, vendorKey: UnityEngine.InputSystem.InputAnalytics.kVendorKey)]
    internal partial class InputExitPlayModeAnalytic : UnityEngine.InputSystem.InputAnalytics.IInputAnalytic
    {
        public const string kEventName = "input_exit_playmode";
        public const int kMaxEventsPerHour = 100; // default: 1000
        public const int kMaxNumberOfElements = 100; // default: 1000

        private static readonly int[] m_Counters = new int[Enum.GetNames(typeof(InputAnalytics.AuthoringApi)).Length];

        /// <summary>
        /// Registers a call to the associated API.
        /// </summary>
        /// <param name="authoringApi">Enumeration identifying the API.</param>
        public static void Register(InputAnalytics.AuthoringApi authoringApi)
        {
            if (suppress)
                return;

            // Note: Currently discards detailed information and only sets a boolean (aggregated) value.
            ++m_Counters[(int)authoringApi];
        }

        /// <summary>
        /// Suppresses the registration of analytics.
        /// </summary>
        /// <remarks>
        /// May be used to temporarily suppress analytics to avoid false positives from internal usage.
        /// </remarks>
        public static bool suppress
        {
            get; set;
        }

        // Note: Internal visibility to simplify unit testing
        internal static void OnPlayModeStateChange(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                // Reset all counters when exiting edit mode
                Array.Clear(m_Counters, 0, m_Counters.Length);

                // Make sure not suppressed
                suppress = false;
            }
            if (change == PlayModeStateChange.ExitingPlayMode)
            {
                // Send analytics when exiting play-mode
                new InputExitPlayModeAnalytic().Send();

                // No reason to not suppress
                suppress = true;
            }
        }

        // Set when code is reloaded in Play mode. Kept in SessionState because the reload clears static fields.
        internal const string kCodeReloadedInPlayModeKey = "InputExitPlayModeAnalytic.CodeReloadedInPlayMode";

        [OnExitingEditMode]
        private static void OnExitingEditMode()
        {
            // Also runs before every code reload in Edit mode and when the Editor quits; only entering Play mode counts.
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                HandleEnteringPlayMode();
        }

        [OnExitingPlayMode]
        private static void OnExitingPlayMode()
        {
            // Also runs before a code reload in Play mode, after which the Editor is still playing.
            HandleExitingPlayMode(isCodeReload: EditorApplication.isPlayingOrWillChangePlaymode);
        }

        // Note: Internal visibility to simplify unit testing
        internal static void HandleEnteringPlayMode()
        {
            // The counters are deliberately not reset here, so that the data stays comparable with earlier releases.
            // With domain reload disabled, later Play sessions repeat the first session's value.
            SessionState.EraseBool(kCodeReloadedInPlayModeKey);
        }

        // Note: Internal visibility to simplify unit testing
        internal static void HandleExitingPlayMode(bool isCodeReload)
        {
            // A code reload clears the counters, so a Play session with a code reload is not reported.
            if (isCodeReload)
                SessionState.SetBool(kCodeReloadedInPlayModeKey, true);
            else if (!SessionState.GetBool(kCodeReloadedInPlayModeKey, false))
                OnPlayModeStateChange(PlayModeStateChange.ExitingPlayMode);
        }

        private InputExitPlayModeAnalytic()
        {
            info = new InputAnalytics.InputAnalyticInfo(kEventName, kMaxEventsPerHour, kMaxNumberOfElements);
        }

        /// <summary>
        /// Represents data collected when exiting play-mode..
        /// </summary>
        /// <remarks>
        /// Ideally this struct should be readonly but then Unity cannot serialize/deserialize it.
        /// </remarks>
        [Serializable]
        public struct Data : UnityEngine.InputSystem.InputAnalytics.IInputAnalyticData
        {
            /// <summary>
            /// Creates a new <c>Data</c> instance.
            /// </summary>
            /// <param name="usesCodeAuthoring">Specifies whether code authoring has been used during play-mode.</param>
            public Data(bool usesCodeAuthoring)
            {
                uses_code_authoring = usesCodeAuthoring;
            }

            /// <summary>
            /// Specifies whether code-authoring (Input Action setup via extensions) was used at least once during play-mode.
            /// </summary>
            public bool uses_code_authoring;
        }

        public bool TryGatherData(out UnityEngine.Analytics.IAnalytic.IData data, out Exception error)
        {
            try
            {
                // Determine aggregated perspective, i.e. was "any" code-authoring API used
                var usedCodeAuthoringDuringPlayMode = false;
                for (var i = 0; i < m_Counters.Length; ++i)
                {
                    if (m_Counters[i] > 0)
                    {
                        usedCodeAuthoringDuringPlayMode = true;
                        break;
                    }
                }

                data = new Data(usedCodeAuthoringDuringPlayMode);
                error = null;
                return true;
            }
            catch (Exception e)
            {
                data = null;
                error = e;
                return false;
            }
        }

        public InputAnalytics.InputAnalyticInfo info { get; }
    }
}

#endif // UNITY_EDITOR
