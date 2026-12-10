using System;
using System.Collections;
using UnityEngine.TestRunner.NUnitExtensions.Runner;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    internal class DisposeTestWorldTask : TestTaskBase
    {
        public DisposeTestWorldTask()
        {
            RunOnError = ErrorRunMode.RunAlways;
            RunOnCancel = true;
        }

        public override IEnumerator Execute(TestJobData testJobData)
        {
            TestRunWorld.Dispose();
            yield break;
        }
    }
}
