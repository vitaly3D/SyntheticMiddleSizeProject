using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering
{
    // UUM-165258
    [TestFixture]
    class RenderPipelineGlobalSettingsPlayerBuildSaveGuardTests
    {
        string m_GlobalSettingsPath;
        string m_OtherAssetPath;

        [SetUp]
        public void SetUp()
        {
            var globalSettings = RenderPipelineGlobalSettingsUtils.Create<DummyRenderPipelineGlobalSettings>(
                "Assets/Tests/RenderPipelineGlobalSettingsPlayerBuildSaveGuardTests.asset");
            m_GlobalSettingsPath = AssetDatabase.GetAssetPath(globalSettings);

            m_OtherAssetPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Tests/RenderPipelineGlobalSettingsPlayerBuildSaveGuardTests_Profile.asset");
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<VolumeProfile>(), m_OtherAssetPath);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(m_GlobalSettingsPath);
            AssetDatabase.DeleteAsset(m_OtherAssetPath);
        }

        [Test]
        public void ExcludeGlobalSettingsWhileBuildingPlayer_BuildingPlayer_SkipsOnlyGlobalSettings()
        {
            var paths = RenderPipelineGlobalSettingsPlayerBuildSaveGuard.ExcludeGlobalSettingsWhileBuildingPlayer(
                new[] { m_GlobalSettingsPath, m_OtherAssetPath }, isBuildingPlayer: true);

            CollectionAssert.AreEqual(new[] { m_OtherAssetPath }, paths);
        }

        [Test]
        public void ExcludeGlobalSettingsWhileBuildingPlayer_NotBuildingPlayer_KeepsAllAssets()
        {
            var paths = RenderPipelineGlobalSettingsPlayerBuildSaveGuard.ExcludeGlobalSettingsWhileBuildingPlayer(
                new[] { m_GlobalSettingsPath, m_OtherAssetPath }, isBuildingPlayer: false);

            CollectionAssert.AreEqual(new[] { m_GlobalSettingsPath, m_OtherAssetPath }, paths);
        }

        [Test]
        public void ExcludeGlobalSettingsWhileBuildingPlayer_PathWithoutAsset_IsKept()
        {
            const string missingPath = "Assets/Tests/RenderPipelineGlobalSettingsPlayerBuildSaveGuardTests_Missing.asset";

            var paths = RenderPipelineGlobalSettingsPlayerBuildSaveGuard.ExcludeGlobalSettingsWhileBuildingPlayer(
                new[] { missingPath }, isBuildingPlayer: true);

            CollectionAssert.AreEqual(new[] { missingPath }, paths);
        }

        [Test]
        public void ExcludeGlobalSettingsWhileBuildingPlayer_NullOrEmpty_ReturnsInput()
        {
            var empty = new string[0];

            Assert.IsNull(RenderPipelineGlobalSettingsPlayerBuildSaveGuard.ExcludeGlobalSettingsWhileBuildingPlayer(null, isBuildingPlayer: true));
            Assert.AreSame(empty, RenderPipelineGlobalSettingsPlayerBuildSaveGuard.ExcludeGlobalSettingsWhileBuildingPlayer(empty, isBuildingPlayer: true));
        }

        [Test]
        public void SaveDirtyGlobalSettings_SavesOnlyGlobalSettings()
        {
            var globalSettings = AssetDatabase.LoadMainAssetAtPath(m_GlobalSettingsPath);
            var otherAsset = AssetDatabase.LoadMainAssetAtPath(m_OtherAssetPath);
            EditorUtility.SetDirty(globalSettings);
            EditorUtility.SetDirty(otherAsset);

            RenderPipelineGlobalSettingsPlayerBuildSaveGuard.SaveDirtyGlobalSettings();

            Assert.IsFalse(EditorUtility.IsDirty(globalSettings));
            Assert.IsTrue(EditorUtility.IsDirty(otherAsset));
        }
    }
}
