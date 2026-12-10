using System;
using System.IO;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEditor.Utils;
using UnityEngine;

namespace UnityEditor.TestTools.TestRunner.CommandLineTest
{
    [Serializable]
    internal class ResultsSavingCallbacks : ScriptableObject, IErrorCallbacks
    {
        [SerializeField]
        public string m_ResultFilePath;

        [SerializeField]
        bool m_ResultsSaved;

        public ResultsSavingCallbacks()
        {
            m_ResultFilePath = GetDefaultResultFilePath();
        }

        public void RunStarted(ITestAdaptor testsToRun)
        {
        }

        public virtual void RunFinished(ITestResultAdaptor testResults)
        {
            if (string.IsNullOrEmpty(m_ResultFilePath))
            {
                m_ResultFilePath = GetDefaultResultFilePath();
            }

            TestRunnerApi.SaveResultToFile(testResults, m_ResultFilePath);
            m_ResultsSaved = true;
        }

        public void TestStarted(ITestAdaptor test)
        {
        }

        public void TestFinished(ITestResultAdaptor result)
        {
        }

        public void OnError(string message)
        {
            if (string.IsNullOrEmpty(m_ResultFilePath))
            {
                m_ResultFilePath = GetDefaultResultFilePath();
            }

            var errorResult = new TestResultAdaptor(message);
            var filePath = m_ResultsSaved
                ? GetErrorFilePath(m_ResultFilePath)
                : m_ResultFilePath;
            TestRunnerApi.SaveResultToFile(errorResult, filePath);
        }

        static string GetErrorFilePath(string resultFilePath)
        {
            var directory = Path.GetDirectoryName(resultFilePath);
            var name = Path.GetFileNameWithoutExtension(resultFilePath);
            var extension = Path.GetExtension(resultFilePath);
            return Path.Combine(directory, name + "-error" + extension);
        }

        private static string GetDefaultResultFilePath()
        {
            var fileName = "TestResults-" + DateTime.Now.Ticks + ".xml";
            var projectPath = Directory.GetCurrentDirectory();
            return Paths.Combine(projectPath, fileName);
        }
    }
}
