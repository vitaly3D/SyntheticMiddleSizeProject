using System;
using System.Collections.Generic;
using UnityEditor.TestTools.TestRunner.Api;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    internal interface ITestRunnerApiMapper
    {
        string GetRunStateFromResultNunitXml(ITestResultAdaptor result);
        TestState GetTestStateFromResult(ITestResultAdaptor result);
        List<string> FlattenTestNames(ITestAdaptor testsToRun);
        TestPlanMessage MapTestToTestPlanMessage(ITestAdaptor testsToRun);
        TestStatusMessage MapTestToTestStartedMessage(ITestAdaptor test);
        TestGroupMessage MapSuiteToSuiteStartedMessage(ITestAdaptor test);
        TestGroupMessage MapToRunRootStartedMessage();
        TestGroupMessage MapToRunRootFinishedMessage(ITestResultAdaptor result);
        TestStatusMessage TestResultToTestFinishedMessage(ITestResultAdaptor result);
        TestGroupMessage TestResultToSuiteFinishedMessage(ITestResultAdaptor result);
    }
}
