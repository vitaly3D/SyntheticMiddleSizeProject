using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering.Tests
{
    class VolumeComponentListEditorTests
    {
        const string k_TempAssetPath = "Assets/VolumeComponentListEditorTests";

        VolumeProfile m_Profile;
        string m_AssetPath;
        VolumeProfileEditor m_Editor;

        [SetUp]
        public void SetUp()
        {
            m_Profile = ScriptableObject.CreateInstance<VolumeProfile>();
            CoreUtils.EnsureFolderTreeInAssetFilePath($"{k_TempAssetPath}/test.asset");
            m_AssetPath = $"{k_TempAssetPath}/Profile_{System.Guid.NewGuid():N}.asset";
            AssetDatabase.CreateAsset(m_Profile, m_AssetPath);
            AssetDatabase.SaveAssets();

            m_Editor = (VolumeProfileEditor)Editor.CreateEditor(m_Profile, typeof(VolumeProfileEditor));
            m_Editor.componentList.Init(m_Profile, m_Editor.serializedObject);

            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Editor != null)
            {
                Object.DestroyImmediate(m_Editor);
                m_Editor = null;
            }

            Undo.ClearAll();

            AssetDatabase.DeleteAsset(m_AssetPath);
            if (AssetDatabase.IsValidFolder(k_TempAssetPath))
                AssetDatabase.DeleteAsset(k_TempAssetPath);
        }

        // UUM-163181
        [Test]
        public void AddComponent_UndoRedo_KeepsComponentAsSubAsset()
        {
            m_Editor.componentList.AddComponent(typeof(ProbeVolumesOptions));
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m_Profile.components[0], out _, out long addedLocalId);

            for (int i = 0; i < 2; ++i)
            {
                Undo.PerformUndo();
                Undo.PerformRedo();
            }

            m_Profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(m_AssetPath);
            Assert.AreEqual(1, m_Profile.components.Count);
            var component = m_Profile.components[0];
            Assert.IsInstanceOf<ProbeVolumesOptions>(component);
            Assert.IsTrue(EditorUtility.IsPersistent(component), "Component should still be a sub-asset after redo");
            Assert.AreEqual(m_AssetPath, AssetDatabase.GetAssetPath(component));

            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(component, out _, out long localId);
            Assert.AreEqual(addedLocalId, localId, "Redo should restore the component at its original local file ID");
        }
    }
}
