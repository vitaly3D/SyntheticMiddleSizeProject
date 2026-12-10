using System;
using System.Collections;
using UnityEditor.Scripting.CodeReload;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    /// <summary>
    /// Switches the native AssemblyLoadContext leak detection to run after every code reload for the duration of the run,
    /// when the Test Runner window asked for it. <see cref="RestoreALCLeakDetectionModeTask"/> switches it back.
    /// </summary>
    internal class SetALCLeakDetectionModeTask : TestTaskBase
    {
        internal Func<AssemblyLoadContextLeakDetector.DetectionMode> GetDetectionMode = AssemblyLoadContextLeakDetector.GetDetectionMode;
        internal Action<AssemblyLoadContextLeakDetector.DetectionMode> SetDetectionMode = AssemblyLoadContextLeakDetector.SetDetectionMode;

        public override IEnumerator Execute(TestJobData testJobData)
        {
            if (testJobData.executionSettings?.featureFlags?.checkALCLeaksEachReload != true)
            {
                yield break;
            }

            testJobData.originalALCLeakDetectionMode = (int)GetDetectionMode();
            SetDetectionMode(AssemblyLoadContextLeakDetector.DetectionMode.EachReload);
        }
    }
}
