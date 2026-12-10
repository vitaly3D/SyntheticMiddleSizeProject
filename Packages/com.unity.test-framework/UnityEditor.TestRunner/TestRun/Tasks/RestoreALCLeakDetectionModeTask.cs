using System;
using System.Collections;
using UnityEditor.Scripting.CodeReload;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    /// <summary>
    /// Restores the native AssemblyLoadContext leak detection mode that <see cref="SetALCLeakDetectionModeTask"/> changed,
    /// also when the run fails or is canceled.
    /// </summary>
    internal class RestoreALCLeakDetectionModeTask : TestTaskBase
    {
        internal Action<AssemblyLoadContextLeakDetector.DetectionMode> SetDetectionMode = AssemblyLoadContextLeakDetector.SetDetectionMode;

        public RestoreALCLeakDetectionModeTask()
        {
            RunOnError = ErrorRunMode.RunAlways;
            RunOnCancel = true;
        }

        public override IEnumerator Execute(TestJobData testJobData)
        {
            if (testJobData.originalALCLeakDetectionMode < 0)
            {
                yield break;
            }

            SetDetectionMode((AssemblyLoadContextLeakDetector.DetectionMode)testJobData.originalALCLeakDetectionMode);
            testJobData.originalALCLeakDetectionMode = -1;
        }
    }
}
