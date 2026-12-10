using System;
using System.IO;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace UnityEditor.TestTools.TestRunner.GUI
{
    /// <summary>
    /// The result of the window's latest run, kept exportable across a domain reload. The result itself
    /// cannot be serialized, so it is written out as the exported XML when the window is serialized.
    /// </summary>
    [Serializable]
    internal class LatestTestResults : ISerializationCallbackReceiver
    {
        internal static readonly string k_Directory = Path.Combine("Temp", "TestRunner");

        [SerializeField]
        internal string m_FilePath;

        [NonSerialized]
        private ITestResultAdaptor m_Result;

        [NonSerialized]
        private bool m_FileIsCurrent;

        public bool IsAvailable => m_Result != null || !string.IsNullOrEmpty(m_FilePath);

        public void Set(ITestResultAdaptor result)
        {
            m_Result = result;
            m_FileIsCurrent = false;
        }

        public void SaveToFile(string filePath)
        {
            if (m_Result != null)
            {
                TestRunnerApi.SaveResultToFile(m_Result, filePath);
            }
            else if (!string.IsNullOrEmpty(m_FilePath))
            {
                File.Copy(m_FilePath, filePath, true);
            }
        }

        public void OnBeforeSerialize()
        {
            // The window is serialized for every layout save too, so a result is written once.
            if (m_Result == null || m_FileIsCurrent)
            {
                return;
            }

            m_FileIsCurrent = true;
            if (string.IsNullOrEmpty(m_FilePath))
            {
                m_FilePath = Path.Combine(k_Directory, $"LatestTestResults-{Guid.NewGuid():N}.xml");
            }

            try
            {
                Directory.CreateDirectory(k_Directory);
                using (var writer = File.CreateText(m_FilePath))
                {
                    new ResultsWriter().WriteResultToStream(m_Result, writer);
                }
            }
            catch (Exception e)
            {
                m_FilePath = null;
                Debug.LogWarning($"The latest test results could not be kept for Export Results after a domain reload: {e.Message}");
            }
        }

        public void OnAfterDeserialize()
        {
            // Temp is deleted when the editor exits, but the window layout keeps the path.
            if (!string.IsNullOrEmpty(m_FilePath) && !File.Exists(m_FilePath))
            {
                m_FilePath = null;
            }
        }
    }
}
