using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace UnityEditor.Rendering.Universal.Test.GlobalSettingsMigration
{
    class ExposureOffByPiMigrationTest : RenderPipelineGraphicsSettingsMigrationTestBase<URPDefaultVolumeProfileSettings>
    {
        const string k_ProfilePath = "Assets/URP/MigrationTests/ExposureOffByPiMigrationProfile.asset";

        const float k_AuthoredExposure = 1f;
        const int k_VersionBeforeOffByPi = 17;

        // The migration adds the override as a sub-asset, so the profile has to exist on disk
        static VolumeProfile CreateProfileAsset()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            CoreUtils.EnsureFolderTreeInAssetFilePath(k_ProfilePath);
            AssetDatabase.CreateAsset(profile, k_ProfilePath);
            return profile;
        }

        static void AddPreOffByPiExposure(VolumeProfile profile, bool overrideExposure)
        {
            var exposure = profile.Add<ExposureVolume>();
            AssetDatabase.AddObjectToAsset(exposure, profile);
            exposure.fixedExposure.overrideState = overrideExposure;
            exposure.fixedExposure.value = k_AuthoredExposure;

            // Writing back the serialized data runs OnAfterDeserialize, as loading a pre-versioning asset does
            var serializedExposure = new SerializedObject(exposure);
            serializedExposure.FindProperty("m_Version").intValue = 0;
            serializedExposure.ApplyModifiedPropertiesWithoutUndo();
        }

        // Version 4 lets the existing step move the profile into URPDefaultVolumeProfileSettings first
        static void SeedGlobalSettings(UniversalRenderPipelineGlobalSettings globalSettingsAsset, VolumeProfile profile)
        {
#pragma warning disable 618 // Type or member is obsolete
            globalSettingsAsset.m_ObsoleteDefaultVolumeProfile = profile;
            globalSettingsAsset.m_AssetVersion = 4;
#pragma warning restore 618
        }

        static bool IsExposureMigrated(URPDefaultVolumeProfileSettings settings, float expectedExposure, out string message)
        {
            if (settings.volumeProfile == null || !settings.volumeProfile.TryGet<ExposureVolume>(out var exposure))
            {
                message = "The default volume profile has no exposure override";
                return false;
            }

            if (!GraphicsSettings.GetRenderPipelineSettings<URPExposureSettings>().UseExposure)
            {
                message = "Exposure must be enabled";
                return false;
            }

            if (!exposure.mode.overrideState || !exposure.fixedExposure.overrideState || exposure.mode.value != ExposureVolume.Mode.Fixed)
            {
                message = "The exposure override must override a fixed exposure mode";
                return false;
            }

            if (!Mathf.Approximately(exposure.fixedExposure.value, expectedExposure))
            {
                message = $"Expected a fixed exposure of {expectedExposure}, got {exposure.fixedExposure.value}";
                return false;
            }

            message = string.Empty;
            return true;
        }

        class TestCase : IRenderPipelineGraphicsSettingsTestCase<URPDefaultVolumeProfileSettings>
        {
            readonly bool m_HasExposure;
            readonly bool m_OverrideExposure;
            readonly float m_ExpectedExposure;

            public TestCase(bool hasExposure, bool overrideExposure, float expectedExposure)
            {
                m_HasExposure = hasExposure;
                m_OverrideExposure = overrideExposure;
                m_ExpectedExposure = expectedExposure;
            }

            public void SetUp(UniversalRenderPipelineGlobalSettings globalSettingsAsset, UniversalRenderPipelineAsset renderPipelineAsset)
            {
                var profile = CreateProfileAsset();
                if (m_HasExposure)
                    AddPreOffByPiExposure(profile, m_OverrideExposure);

                SeedGlobalSettings(globalSettingsAsset, profile);
            }

            public void TearDown(UniversalRenderPipelineGlobalSettings globalSettingsAsset, UniversalRenderPipelineAsset renderPipelineAsset)
            {
                AssetDatabase.DeleteAsset(k_ProfilePath);
            }

            public bool IsMigrationCorrect(URPDefaultVolumeProfileSettings settings, out string message)
            {
                return IsExposureMigrated(settings, m_ExpectedExposure, out message);
            }
        }

        static TestCaseData[] s_TestCaseDatas =
        {
            new TestCaseData(new TestCase(hasExposure: true, overrideExposure: true, k_AuthoredExposure + ExposureVolume.k_OffByPiCompensationEV))
                .SetName("When the default volume profile overrides the fixed exposure, the authored value is shifted by -log2(PI)"),
            new TestCaseData(new TestCase(hasExposure: true, overrideExposure: false, ExposureVolume.k_OffByPiCompensationEV))
                .SetName("When the default volume profile does not override the fixed exposure, the exposure is set to -log2(PI)"),
            new TestCaseData(new TestCase(hasExposure: false, overrideExposure: false, ExposureVolume.k_OffByPiCompensationEV))
                .SetName("When the default volume profile has no exposure override, one is added with a fixed exposure of -log2(PI)"),
        };

        [Test, TestCaseSource(nameof(s_TestCaseDatas))]
        public void PerformMigration(IRenderPipelineGraphicsSettingsTestCase<URPDefaultVolumeProfileSettings> testCase)
        {
            base.DoTest(testCase);
        }

        [Test]
        public void WithoutDefaultVolumeProfile_OneIsCreatedWithTheCompensation()
        {
            var defaultProfileSettings = GraphicsSettings.GetRenderPipelineSettings<URPDefaultVolumeProfileSettings>();
            Assert.IsNotNull(defaultProfileSettings);
            defaultProfileSettings.volumeProfile = null;
            m_Instance.m_AssetVersion = k_VersionBeforeOffByPi;

            UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());

            Assert.AreEqual(UniversalRenderPipelineGlobalSettings.k_LastVersion, m_Instance.m_AssetVersion);
            var settings = GraphicsSettings.GetRenderPipelineSettings<URPDefaultVolumeProfileSettings>();
            Assert.AreEqual(k_CreatedProfilePath, AssetDatabase.GetAssetPath(settings.volumeProfile));
            Assert.IsTrue(IsExposureMigrated(settings, ExposureVolume.k_OffByPiCompensationEV, out var message), message);
            Assert.IsTrue(AssetDatabase.LoadAllAssetsAtPath(k_CreatedProfilePath).OfType<ExposureVolume>().Any(),
                "The exposure override must be saved as a sub-asset of the created profile");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RunningTheMigrationTwice_DoesNotApplyTheCompensationTwice(bool overrideExposure)
        {
            float expectedExposure = (overrideExposure ? k_AuthoredExposure : 0f) + ExposureVolume.k_OffByPiCompensationEV;
            try
            {
                var profile = CreateProfileAsset();
                AddPreOffByPiExposure(profile, overrideExposure);
                SeedGlobalSettings(m_Instance, profile);

                UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());
                m_Instance.m_AssetVersion = k_VersionBeforeOffByPi;
                UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());

                var settings = GraphicsSettings.GetRenderPipelineSettings<URPDefaultVolumeProfileSettings>();
                Assert.IsTrue(IsExposureMigrated(settings, expectedExposure, out var message), message);
            }
            finally
            {
                AssetDatabase.DeleteAsset(k_ProfilePath);
            }
        }

        // The editor behavior mode does not tell which renderer a project uses, so it must not skip the compensation
        [Test]
        public void ProjectIn2DMode_StillEnablesExposureAndAppliesTheCompensation()
        {
            var previousBehaviorMode = EditorSettings.defaultBehaviorMode;
            try
            {
                EditorSettings.defaultBehaviorMode = EditorBehaviorMode.Mode2D;
                var profile = CreateProfileAsset();
                SeedGlobalSettings(m_Instance, profile);

                UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());

                var settings = GraphicsSettings.GetRenderPipelineSettings<URPDefaultVolumeProfileSettings>();
                Assert.IsTrue(IsExposureMigrated(settings, ExposureVolume.k_OffByPiCompensationEV, out var message), message);
            }
            finally
            {
                EditorSettings.defaultBehaviorMode = previousBehaviorMode;
                AssetDatabase.DeleteAsset(k_ProfilePath);
            }
        }

        [Test]
        public void ProfileNotSavedOnDisk_LogsWarningAndStillBumpsVersion()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            try
            {
                SeedGlobalSettings(m_Instance, profile);

                UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());

                LogAssert.Expect(LogType.Warning, new Regex("Off-by-pi migration could not save the exposure compensation"));
                Assert.AreEqual(UniversalRenderPipelineGlobalSettings.k_LastVersion, m_Instance.m_AssetVersion);
                var settings = GraphicsSettings.GetRenderPipelineSettings<URPDefaultVolumeProfileSettings>();
                Assert.IsTrue(IsExposureMigrated(settings, ExposureVolume.k_OffByPiCompensationEV, out var message), message);
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }
    }
}
