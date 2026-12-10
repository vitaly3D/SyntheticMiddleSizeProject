using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine.TestRunner.TestProtocol;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    internal class TestRunnerApiMapper : ITestRunnerApiMapper
    {
        internal ITestSourceLocator sourceLocator = TestSourceLocator.Instance;
        private readonly string _projectRepoPath;

        // Span ids and parents come from the span context, which this mapper drives as tests and suites start and finish.
        public TestRunnerApiMapper(string projectRepoPath)
        {
            _projectRepoPath = projectRepoPath;
        }

        public TestPlanMessage MapTestToTestPlanMessage(ITestAdaptor testsToRun)
        {
            SpanContext.BeginRun();
            var testsNames = testsToRun != null ? FlattenTestNames(testsToRun) : new List<string>();

            return new TestPlanMessage
            {
                Tests = testsNames,
            };
        }

        public TestStatusMessage MapTestToTestStartedMessage(ITestAdaptor test)
        {
            var frame = SpanContext.StartNode(SpanKey(test));

            return new TestStatusMessage
            {
                Phase = "Begin",
                Name = test.FullName,
                State = TestState.Inconclusive,
                SpanId = frame.spanId,
                ParentSpanId = frame.parentSpanId,
                Categories = test.Categories != null ? new List<string>(test.Categories) : null,
                Classname = test.TypeInfo?.FullName,
                MethodName = test.Method?.Name,
                UniqueName = test.UniqueName,
                Iteration = frame.iteration,
            };
        }

        // The single run-level root suite, emitted once from Run Started/Finished, with the span context's run span id.
        // parentSpanId is omitted so the consumer files it under the editor ProcessInfo span, which the producer cannot
        // name.
        string RunRootName() =>
            string.IsNullOrEmpty(_projectRepoPath) ? "TestRun" : Path.GetFileName(_projectRepoPath.TrimEnd('/', '\\'));

        public TestGroupMessage MapToRunRootStartedMessage() =>
            new TestGroupMessage
            {
                Phase = "Begin",
                Name = RunRootName(),
                SpanId = SpanContext.RunSpanId,
            };

        public TestGroupMessage MapToRunRootFinishedMessage(ITestResultAdaptor result) =>
            new TestGroupMessage
            {
                Phase = "End",
                Name = RunRootName(),
                Duration = result != null && result.Duration > 0 ? (long)(result.Duration * 1000) : 0,
                SpanId = SpanContext.RunSpanId,
            };

        static string SpanKey(ITestAdaptor test) => test.UniqueName ?? test.FullName;

        public TestGroupMessage MapSuiteToSuiteStartedMessage(ITestAdaptor test)
        {
            var frame = SpanContext.StartNode(SpanKey(test));

            // A TestGroup, not a TestSuite: every node here nests inside the single UTR-generated run suite.
            return new TestGroupMessage
            {
                Phase = "Begin",
                Name = FormatTestName(test.FullName),
                SpanId = frame.spanId,
                ParentSpanId = frame.parentSpanId,
            };
        }

        // Strip the directory path when the suite name is a DLL path so the consumer shows the
        // assembly name rather than the full on-disk path.
        static string FormatTestName(string name) =>
            !string.IsNullOrEmpty(name) && name.EndsWith(".dll", System.StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(name) : name;

        public TestStatusMessage TestResultToTestFinishedMessage(ITestResultAdaptor result)
        {
            string filePathString = default;
            int? lineNumber = null;
            if (result.Test.Method != null && result.Test.TypeInfo != null)
            {
                var method = result.Test.Method.MethodInfo;
                var type = result.Test.TypeInfo.Type;
                var fileOpenInfo = sourceLocator.GetSourceLocation(type, method);
                filePathString = !string.IsNullOrEmpty(_projectRepoPath) ? Path.Combine(_projectRepoPath, fileOpenInfo.FilePath) : fileOpenInfo.FilePath;
                lineNumber = fileOpenInfo.LineNumber;
            }

            var frame = SpanContext.FinishNode(SpanKey(result.Test));

            return new TestStatusMessage
            {
                Phase = "End",
                Name = result.Test.FullName,
                Duration = (long)Convert.ToUInt64(result.Duration * 1000),
                DurationMicroseconds = (long)Convert.ToUInt64(result.Duration * 1000000),
                Message = result.Message,
                State = GetTestStateFromResult(result),
                StackTrace = result.StackTrace,
                FileName = filePathString,
                LineNumber = lineNumber,
                Iteration = frame.iteration,
                SpanId = frame.spanId,
                ParentSpanId = frame.parentSpanId,
                Classname = result.Test.TypeInfo?.FullName,
                MethodName = result.Test.Method?.Name,
                UniqueName = result.Test.UniqueName,
            };
        }

        public TestGroupMessage TestResultToSuiteFinishedMessage(ITestResultAdaptor result)
        {
            var frame = SpanContext.FinishNode(SpanKey(result.Test));

            return new TestGroupMessage
            {
                Phase = "End",
                Name = FormatTestName(result.Test.FullName),
                // Guard against negative/NaN durations (precision, skipped suites): Convert.ToUInt64
                // throws OverflowException on those, whereas the guarded cast yields 0.
                Duration = result.Duration > 0 ? (long)(result.Duration * 1000) : 0,
                SpanId = frame.spanId,
                ParentSpanId = frame.parentSpanId,
            };
        }

        public string GetRunStateFromResultNunitXml(ITestResultAdaptor result)
        {
            var doc = new XmlDocument();
            doc.LoadXml(result.ToXml().OuterXml);
            return doc.FirstChild.Attributes["runstate"].Value;
        }

        public TestState GetTestStateFromResult(ITestResultAdaptor result)
        {
            var state = TestState.Failure;

            if (result.TestStatus == TestStatus.Passed)
            {
                state = TestState.Success;
            }
            else if (result.TestStatus == TestStatus.Skipped)
            {
                state = TestState.Skipped;

                if (result.ResultState.ToLowerInvariant().EndsWith("ignored"))
                {
                    state = TestState.Ignored;
                }
            }
            else
            {
                if (result.ResultState.ToLowerInvariant().Equals("inconclusive"))
                {
                    state = TestState.Inconclusive;
                }

                if (result.ResultState.ToLowerInvariant().EndsWith("cancelled") ||
                    result.ResultState.ToLowerInvariant().EndsWith("error"))
                {
                    state = TestState.Error;
                }
            }

            return state;
        }

        public List<string> FlattenTestNames(ITestAdaptor test)
        {
            var results = new List<string>();

            if (!test.IsSuite)
                results.Add(test.FullName);

            if (test.Children != null && test.Children.Any())
                foreach (var child in test.Children)
                    results.AddRange(FlattenTestNames(child));

            return results;
        }
    }

    // Shared classification of nodes in the NUnit adaptor tree.
    internal static class TestTree
    {
        // The Unity-generated run container (productName-derived, reload-unstable) only holds the test
        // assemblies, so it is suppressed and replaced by the stable RunRoot. Detected as a top-level
        // suite whose children are all assemblies — not by empty parent name alone, which also matches a
        // meaningful parentless top (e.g. a scene group with a [SetUpFixture] child) that must stay emitted.
        public static bool IsDisposableRunContainer(ITestAdaptor test) =>
            IsDisposableRunContainer(test, test.Children);

        // Finish-path overload: remote finish builds result.Test without ApplyChildren(), so
        // result.Test.Children is null — take children from the result tree (populated on every path),
        // else the container's End escapes suppression as an orphan.
        public static bool IsDisposableRunContainer(ITestResultAdaptor result) =>
            IsDisposableRunContainer(result.Test, result.Children?.Select(child => child.Test));

        static bool IsDisposableRunContainer(ITestAdaptor test, IEnumerable<ITestAdaptor> children)
        {
            // A test assembly is never the container (its children are fixtures, not assemblies).
            if (test.IsTestAssembly)
                return false;

            // Key top-level on the parent-name fields, not Parent: remote paths never set the Parent
            // object, and a post-reload adaptor can have null Parent yet carry parent names.
            if (!string.IsNullOrEmpty(test.ParentUniqueName) || !string.IsNullOrEmpty(test.ParentFullName))
                return false;

            // Container = no non-assembly child (assembly-only OR empty). Empty counts because on a
            // filtered run the container's Begin sees the assemblies but its finish-side tree drops them;
            // keying on "no non-assembly child" keeps Begin and End on the same verdict, so the End can't
            // orphan. (A scene group, by contrast, carries its non-assembly child through both phases.)
            if (children != null)
                foreach (var child in children)
                    if (!child.IsTestAssembly)
                        return false;

            return true;
        }
    }
}
