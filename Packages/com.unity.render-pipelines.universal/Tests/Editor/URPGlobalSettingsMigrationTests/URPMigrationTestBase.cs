using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Test
{
    interface IGlobalSettingsMigrationTestCaseBase
    {
        void SetUp(UniversalRenderPipelineGlobalSettings globalSettingsAsset,
            UniversalRenderPipelineAsset renderPipelineAsset);

        void TearDown(UniversalRenderPipelineGlobalSettings globalSettingsAsset,
            UniversalRenderPipelineAsset renderPipelineAsset)
        {
        }
    }

    interface IGlobalSettingsMigrationTestCase : IGlobalSettingsMigrationTestCaseBase
    {
        bool IsMigrationCorrect(out string message);
    }

    interface
        IRenderPipelineGraphicsSettingsTestCase<TRenderPipelineGraphicsSettings> : IGlobalSettingsMigrationTestCaseBase
        where TRenderPipelineGraphicsSettings : class, IRenderPipelineGraphicsSettings
    {
        bool IsMigrationCorrect(TRenderPipelineGraphicsSettings settings, out string message);
    }

    abstract class GlobalSettingsMigrationTestBase
    {
        // Migrating settings without a profile creates one at this path, replacing the project's own profile
        protected const string k_CreatedProfilePath = "Assets/DefaultVolumeProfile.asset";
        const string k_ProjectProfileBackupPath = "Assets/URP/MigrationTests/DefaultVolumeProfileBackup.asset";

        protected UniversalRenderPipelineGlobalSettings m_Instance;
        protected UniversalRenderPipelineGlobalSettings m_OldInstance;
        protected UniversalRenderPipelineAsset m_Asset;

        bool m_ProfileBackedUp;
        bool m_HadProjectProfile;
        VolumeProfile m_PreviousGlobalDefaultProfile;

        [OneTimeSetUp]
        public void OneTimeSetup()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset rpAsset)
            {
                Assert.Ignore($"This test will be only executed when URP is the current pipeline");
                return;
            }

            m_Asset = rpAsset;
            m_OldInstance =
                EditorGraphicsSettings.GetRenderPipelineGlobalSettingsAsset<UniversalRenderPipeline>() as
                    UniversalRenderPipelineGlobalSettings;

            // Must happen before creating the global settings instance, as its Reset creates a profile at k_CreatedProfilePath
            BackUpProjectProfile();

            m_Instance = ScriptableObject.CreateInstance<UniversalRenderPipelineGlobalSettings>();
            m_Instance.name = nameof(GlobalSettingsMigrationTestBase);
            EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<UniversalRenderPipeline>(m_Instance);

            string assetPath = $"Assets/URP/MigrationTests/{m_Instance.name}.asset";
            CoreUtils.EnsureFolderTreeInAssetFilePath(assetPath);
            AssetDatabase.CreateAsset(m_Instance, assetPath);
            AssetDatabase.SaveAssets();
        }

        [SetUp]
        public void SetUp()
        {
            Unity.RenderPipelines.Core.Runtime.Shared.InternalRenderPipelineGlobalSettingsUtils.ClearMigratedRenderPipelines();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<UniversalRenderPipeline>(m_OldInstance);

            if (m_Instance != null)
            {
                string assetPath = AssetDatabase.GetAssetPath(m_Instance);
                AssetDatabase.DeleteAsset(assetPath);
            }

            RestoreProjectProfile();
        }

        void BackUpProjectProfile()
        {
            m_PreviousGlobalDefaultProfile = VolumeManager.instance.isInitialized ? VolumeManager.instance.globalDefaultProfile : null;

            // A run that was aborted before restoring leaves the project's profile at the backup path
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(k_CreatedProfilePath) == null &&
                AssetDatabase.LoadAssetAtPath<VolumeProfile>(k_ProjectProfileBackupPath) != null)
                Assert.IsEmpty(AssetDatabase.MoveAsset(k_ProjectProfileBackupPath, k_CreatedProfilePath));

            m_HadProjectProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(k_CreatedProfilePath) != null;
            if (m_HadProjectProfile)
            {
                CoreUtils.EnsureFolderTreeInAssetFilePath(k_ProjectProfileBackupPath);
                Assert.IsEmpty(AssetDatabase.MoveAsset(k_CreatedProfilePath, k_ProjectProfileBackupPath));
            }

            m_ProfileBackedUp = true;
        }

        void RestoreProjectProfile()
        {
            if (!m_ProfileBackedUp)
                return;

            m_ProfileBackedUp = false;
            AssetDatabase.DeleteAsset(k_CreatedProfilePath);
            if (m_HadProjectProfile)
            {
                AssetDatabase.MoveAsset(k_ProjectProfileBackupPath, k_CreatedProfilePath);
                m_HadProjectProfile = false;
            }

            if (m_PreviousGlobalDefaultProfile != null)
                VolumeManager.instance.SetGlobalDefaultProfile(m_PreviousGlobalDefaultProfile);
        }
    }

    abstract class GlobalSettingsMigrationTest : GlobalSettingsMigrationTestBase
    {
        protected void DoTest(IGlobalSettingsMigrationTestCase testCase)
        {
            Assert.IsNotNull(testCase);

            testCase.SetUp(m_Instance, m_Asset);

            UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());
            bool migrationIsPerformed =
                m_Instance.m_AssetVersion == UniversalRenderPipelineGlobalSettings.k_LastVersion;
            bool migrationIsCorrect = false;
            string errorMessage = string.Empty;
            if (migrationIsPerformed)
            {
                migrationIsCorrect = testCase.IsMigrationCorrect(out errorMessage);
            }

            testCase.TearDown(m_Instance, m_Asset);

            Assert.IsTrue(migrationIsPerformed, "Unable to perform the migration");
            Assert.IsTrue(migrationIsCorrect, errorMessage);
        }
    }

    abstract class
        RenderPipelineGraphicsSettingsMigrationTestBase<TRenderPipelineGraphicsSettings> :
        GlobalSettingsMigrationTestBase
        where TRenderPipelineGraphicsSettings : class, IRenderPipelineGraphicsSettings
    {
        protected void DoTest(IRenderPipelineGraphicsSettingsTestCase<TRenderPipelineGraphicsSettings> testCase)
        {
            Assert.IsNotNull(testCase);
            m_Instance.name = $"{typeof(TRenderPipelineGraphicsSettings).Name}";

            testCase.SetUp(m_Instance, m_Asset);

            UniversalRenderPipelineGlobalSettings.UpgradeAsset(m_Instance.GetEntityId());
            bool migrationIsPerformed =
                m_Instance.m_AssetVersion == UniversalRenderPipelineGlobalSettings.k_LastVersion;
            bool migrationIsCorrect = false;
            string errorMessage = string.Empty;
            if (migrationIsPerformed)
            {
                migrationIsCorrect = testCase.IsMigrationCorrect(
                    GraphicsSettings.GetRenderPipelineSettings<TRenderPipelineGraphicsSettings>(),
                    out errorMessage);
            }

            testCase.TearDown(m_Instance, m_Asset);

            Assert.IsTrue(migrationIsPerformed, "Unable to perform the migration");
            Assert.IsTrue(migrationIsCorrect, errorMessage);
        }
    }
}
