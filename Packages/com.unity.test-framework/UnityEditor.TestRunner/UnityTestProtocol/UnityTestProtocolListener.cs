using System;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.TestRunner.TestProtocol;
using UnityEngine.TestTools;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    internal class UnityTestProtocolListener : ITestRunReporter
    {
        private IUtpMessageReporter m_UtpMessageReporter;

        public UnityTestProtocolListener(string projectPath)
        {
            m_UtpMessageReporter = new UtpMessageReporter(new UtpDebugLogger(), projectPath);
        }

        public void RunStarted(ITestAdaptor testsToRun)
        {
            m_UtpMessageReporter.ReportTestRunStarted(testsToRun);
        }

        public void RunFinished(ITestResultAdaptor testResults)
        {
            m_UtpMessageReporter.ReportTestRunFinished(testResults);
        }

        public void TestStarted(ITestAdaptor test)
        {
            m_UtpMessageReporter.ReportTestStarted(test);
        }

        public void TestFinished(ITestResultAdaptor result)
        {
            m_UtpMessageReporter.ReportTestFinished(result);
        }

        public bool IsOwnLogMessage(string message) => message.StartsWith(UtpDebugLogger.UtpPrefix);

        public string Begin(string name) => SpanContext.BeginCustom(name);

        public void End(string id) => SpanContext.EndCustom(id);

        public void Record(string name, DateTime startUtc, DateTime endUtc) =>
            SpanContext.RecordCustom(name, CustomSpan.ToUnixMs(startUtc), CustomSpan.ToUnixMs(endUtc));
    }
}
