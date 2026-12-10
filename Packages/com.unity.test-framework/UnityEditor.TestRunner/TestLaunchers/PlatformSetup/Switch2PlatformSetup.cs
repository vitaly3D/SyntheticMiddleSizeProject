namespace UnityEditor.TestTools.TestRunner
{
    internal class Switch2PlatformSetup : IPlatformSetup
    {
        public void Setup()
        {
            EditorUserBuildSettings.development = true;
#if UNITY_SWITCH2
            UnityEditor.Switch2.EditorUserBuildSettingsUtility.PrepareForNativeAndSRPTestRun();
#endif
        }

        public void PostBuildAction()
        {
        }

        public void PostSuccessfulBuildAction()
        {
        }

        public void PostSuccessfulLaunchAction()
        {
        }

        public void CleanUp()
        {
        }
    }
}
