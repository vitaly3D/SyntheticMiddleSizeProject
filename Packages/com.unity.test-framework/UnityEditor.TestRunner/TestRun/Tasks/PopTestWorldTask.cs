using System;
using System.Collections;
using UnityEngine.TestRunner.NUnitExtensions.Runner;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    internal class PopTestWorldTask : TestTaskBase
    {
        public PopTestWorldTask()
        {
            RunOnError = ErrorRunMode.RunAlways;
            RunOnCancel = true;
        }

        public override IEnumerator Execute(TestJobData testJobData)
        {
            TestRunWorld.Pop();
            yield break;
        }
    }
}
