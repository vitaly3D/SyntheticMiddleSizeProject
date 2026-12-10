using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor.Scripting.CodeReload;
using UnityEditorInternal;
using UnityEngine;

namespace UnityEditor.TestTools.TestRunner.TestRun.Tasks
{
    /// <summary>
    /// Forces one last code reload at the end of the run and checks that the reloadable
    /// AssemblyLoadContext actually unloaded. A test that leaves anything referencing a test assembly
    /// alive pins the ALC: the run itself stays green, but every later reload in the same editor
    /// session keeps the old assemblies loaded.
    ///
    /// Runs after <see cref="UnlockReloadAssembliesTask"/> - the reload cannot happen while the run
    /// still holds the assembly reload lock. Leaks that are known and owned elsewhere are excluded by
    /// <c>LeakDetectorAllowList</c>; only identities outside that list fail the run.
    /// </summary>
    internal class ALCLeakDetectionTask : TestTaskBase
    {
        // A wall-clock budget rather than an update count: an editor in batch mode ticks orders of
        // magnitude faster than an interactive one, so the same number of updates is a couple of
        // seconds there and half a minute on a developer machine. Only idle time counts: a run that
        // switched build target leaves a full compile running past its end, and the reload that
        // follows it is the one this task is waiting for.
        internal const double k_ReloadTimeoutSeconds = 120;
        internal const double k_MaxWaitSeconds = 1800;

        // The editor discards a reload request outright when the asset database has editing open,
        // so asking once is not enough.
        internal const double k_ReloadRequestIntervalSeconds = 5;

        internal const string k_EnableCommandLineArg = "-enable-alc-leak-detection";

        // Until the unload finishes, the scan walks the whole previous generation as live objects.
        internal const int k_CollectionsBeforeLeakCheck = 5;

        internal Action RequestScriptReload = EditorUtility.RequestScriptReload;
        internal Action CollectGarbage = () =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        };
        internal Func<string[]> GetCommandLineArgs = Environment.GetCommandLineArgs;
        internal Action<string> LogWarning = Debug.LogWarning;
        internal Func<double> CurrentTime = () => EditorApplication.timeSinceStartup;
        internal Func<bool> ScriptReloadRequested = InternalEditorUtility.IsScriptReloadRequested;
        internal Func<bool> IsCompiling = () => EditorApplication.isCompiling;
        internal Func<bool> IsUpdating = () => EditorApplication.isUpdating;
        internal Func<TestJobData, bool> IsAnotherRunActive = data =>
            TestJobDataHolder.instance.TestRuns.Any(run => run.isRunning && run.guid != data.guid);

        internal Func<string> DescribeReloadState = () =>
            $"Reload still requested: {InternalEditorUtility.IsScriptReloadRequested()}. " +
            $"Assembly reload locked: {!EditorApplication.CanReloadAssemblies()}. " +
            $"Compiling: {EditorApplication.isCompiling}. " +
            $"Importing assets: {EditorApplication.isUpdating}.";

        internal Func<IEnumerable<LeakIdentity>> DetectLeakIdentities = () =>
            LeakDetectorAllowList.GetLeakIdentities(
                AssemblyLoadContextLeakDetector.RunLeakDetectionWithFullReport(GetReportPath()));

        public override IEnumerator Execute(TestJobData testJobData)
        {
            var featureFlags = testJobData.executionSettings?.featureFlags;
            if (featureFlags?.checkALCLeaks != true && featureFlags?.checkALCLeaksEachReload != true && !GetCommandLineArgs().Contains(k_EnableCommandLineArg))
            {
                yield break;
            }

            // A synchronous run blocks the editor loop, so the reload could only land after the run returned.
            if (testJobData.executionSettings?.runSynchronously == true)
            {
                yield break;
            }

            if (!testJobData.alcLeakDetectionReloadRequested)
            {
                // A reload requested here would land inside the enclosing run, which checks for leaks when it ends.
                if (IsAnotherRunActive(testJobData))
                {
                    yield break;
                }

                testJobData.alcLeakDetectionReloadRequested = true;
                RequestScriptReload();

                // The reload destroys this enumerator along with the rest of the reloadable ALC, and the
                // run is resumed from TestJobDataHolder into the branch below. Yielding until then keeps
                // any later task off the old domain.
                var start = CurrentTime();
                var previous = start;
                var idleSeconds = 0.0;
                var nextRequest = start + k_ReloadRequestIntervalSeconds;
                while (idleSeconds < k_ReloadTimeoutSeconds && previous - start < k_MaxWaitSeconds)
                {
                    yield return null;

                    var now = CurrentTime();
                    var compiling = IsCompiling();
                    if (!compiling && !IsUpdating())
                    {
                        idleSeconds += now - previous;
                    }

                    previous = now;

                    if (now < nextRequest)
                    {
                        continue;
                    }

                    nextRequest = now + k_ReloadRequestIntervalSeconds;

                    // A compilation clears the request and reloads on its own once it completes, so
                    // re-asking during one would only add a second reload.
                    if (!compiling && !ScriptReloadRequested())
                    {
                        RequestScriptReload();
                    }
                }

                // Skipping the check beats failing the run. This task runs last, so a throw here is
                // reported as an unexpected run error, which exits the editor non-zero and takes every
                // test still queued behind this run in the same invocation with it - a diagnostic pass
                // that cannot run must not be able to hide a suite.
                LogWarning(
                    $"ALC leak detection requested a code reload, but it did not happen within {previous - start:F0} seconds ({idleSeconds:F0} of them not compiling or importing), so the leak check was skipped. " +
                    "Either an assembly reload lock is held from outside the test run, or an AssetDatabase.StartAssetEditing scope was left open, which makes the editor discard the reload request. " +
                    DescribeReloadState());
                yield break;
            }

            // Let the unload the reload started run its finalizers before anything is called a leak.
            for (var i = 0; i < k_CollectionsBeforeLeakCheck; ++i)
            {
                CollectGarbage();
                yield return null;
            }

            var observed = DetectLeakIdentities();

            var unused = LeakDetectorAllowList.GetUnusedEntries(observed);
            if (unused.Count > 0)
            {
                LogWarning(FormatUnusedEntriesWarning(unused));
            }

            var disallowed = LeakDetectorAllowList.GetDisallowedLeaks(observed);
            if (disallowed.Count > 0)
            {
                throw new Exception(FormatFailureMessage(disallowed));
            }
        }

        // Same shape as the per-reload reports Unity.Private.Scripting writes, so one
        // Logs/ALCLeaks*.json glob collects both and neither overwrites the other.
        static string GetReportPath() =>
            Path.Combine(
                Directory.GetCurrentDirectory(),
                "Logs",
                $"ALCLeaks-{System.Diagnostics.Process.GetCurrentProcess().Id}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json");

        static string FormatFailureMessage(SortedDictionary<LeakIdentity, int> disallowed)
        {
            var message = new StringBuilder();
            message.Append("AssemblyLoadContext leak detection found ");
            message.Append(disallowed.Count);
            message.Append(disallowed.Count == 1 ? " leak identity" : " leak identities");
            message.AppendLine(" that are not on the known-leak allow list:");

            foreach (var pair in disallowed)
                message.AppendLine("  " + pair.Key + " (x" + pair.Value + ")");

            message.AppendLine("See Logs/ALCLeaks.json for the full report, including the path to root.");
            message.Append("If the leak is pre-existing and not yours to fix, add it to Editor/Mono/Scripting/LeakDetectorAllowList.gen.cs and have the addition reviewed.");
            return message.ToString();
        }

        static string FormatUnusedEntriesWarning(List<LeakAllowListEntry> unused)
        {
            var message = new StringBuilder();
            message.AppendLine("The following ALC leak allow list entries did not match anything in this run. They may be stale, or they may simply not apply to this project:");

            foreach (var entry in unused)
                message.AppendLine("  " + entry.Identity + " (" + entry.OwningTeam + ", " + entry.TrackingTicket + ")");

            return message.ToString();
        }
    }
}
