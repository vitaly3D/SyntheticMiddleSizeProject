using System;

namespace UnityEngine.TestRunner.NUnitExtensions.Runner
{
    [Serializable]
    internal class FeatureFlags
    {
        public bool fileCleanUpCheck;
        public bool requiresSplashScreen;
        public bool strictDomainReload;
        public bool disableNestedEnumeratorBugfix;

        // Set by the Test Runner window toggle; command-line runs opt in with -enable-alc-leak-detection
        public bool checkALCLeaks;

        // Set by the Test Runner window; command-line runs opt in with -enable-alc-leak-detection each-reload
        public bool checkALCLeaksEachReload;
    }
}
