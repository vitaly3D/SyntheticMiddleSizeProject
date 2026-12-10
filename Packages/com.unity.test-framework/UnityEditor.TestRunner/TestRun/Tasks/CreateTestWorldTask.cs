using System;
using System.Collections;
using UnityEngine.TestRunner.NUnitExtensions.Runner;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    internal class CreateTestWorldTask : TestTaskBase
    {
        public override IEnumerator Execute(TestJobData testJobData)
        {
            TestRunWorld.Create();
            yield break;
        }
    }
}
