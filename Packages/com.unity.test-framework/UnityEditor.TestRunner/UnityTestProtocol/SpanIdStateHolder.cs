using UnityEngine.TestRunner.TestProtocol;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    // ScriptableSingleton survives domain reloads (cf. CallbacksHolder, RunData), rehydrating [SerializeField] state.
    internal class SpanIdStateHolder : ScriptableSingleton<SpanIdStateHolder>
    {
        [UnityEngine.SerializeField]
        SpanContextState m_State = new SpanContextState();

        public SpanContextState State => m_State;
    }
}
