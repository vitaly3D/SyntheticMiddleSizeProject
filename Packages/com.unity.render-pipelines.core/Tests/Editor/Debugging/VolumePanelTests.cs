using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering.Tests
{
    partial class RenderingDebuggerTests
    {
        class Volumes
        {
            static TestCaseData[] s_TestCaseDatasVolumeParameters =
            {
                new TestCaseData(null).Returns("N/A"), new TestCaseData(new FloatParameter(101.01f)).Returns("101.01"),
                new TestCaseData(new BoolParameter(true)).Returns("True"),
                new TestCaseData(new BoolParameter(false)).Returns("False"),
                new TestCaseData(new IntParameter(1000)).Returns("1000"),
                new TestCaseData(new ColorParameter(Color.red)).Returns("RGBA(1.000, 0.000, 0.000, 1.000)"),
                new TestCaseData(new IntParameter(1000, overrideState: false)).Returns("1000"), // Extract value should give the proper value
            };

            [Test, TestCaseSource(nameof(s_TestCaseDatasVolumeParameters))]
            public string ExtractResult(VolumeParameter parameter)
            {
                return DebugDisplaySettingsVolume.ExtractResult(parameter);
            }

            static TestCaseData[] s_TestCaseDatasCreateParameterWidget =
            {
                new TestCaseData(null).Returns("N/A"),
                new TestCaseData(new FloatParameter(101.01f, overrideState: true)).Returns("101.01"),
                new TestCaseData(new BoolParameter(true, overrideState: true)).Returns("True"),
                new TestCaseData(new BoolParameter(false, overrideState: true)).Returns("False"),
                new TestCaseData(new IntParameter(1000, overrideState: true)).Returns("1000"),
                new TestCaseData(new ColorParameter(Color.red, overrideState: true)).Returns("RGBA(1.000, 0.000, 0.000, 1.000)"),
                new TestCaseData(new IntParameter(1000, overrideState: false)).Returns("1000"),
            };

            [Test, TestCaseSource(nameof(s_TestCaseDatasCreateParameterWidget))]
            public string CreateParameterWidget(VolumeParameter parameter)
            {
                var widget = DebugDisplaySettingsVolume.WidgetFactory.CreateVolumeParameterWidget(string.Empty, false, parameter);
                if (widget is DebugUI.Value value)
                    return value.getter() as string;
                if (widget is DebugUI.ColorField colorField)
                    return colorField.getter().ToString();

                return "Not Implemented";
            }

            // UUM-165593
            [Test]
            public void AreVolumesChanged_VolumeRestoredWithSameEntityId_ReturnsTrue()
            {
                var go = new GameObject("Volume");
                var oldVolume = go.AddComponent<Volume>();
                var goEntityId = go.GetEntityId();
                try
                {
                    Undo.DestroyObjectImmediate(go);
                    Undo.PerformUndo();

                    var restoredGo = EditorUtility.EntityIdToObject(goEntityId) as GameObject;
                    Assert.IsNotNull(restoredGo);
                    var newVolume = restoredGo.GetComponent<Volume>();
                    Assert.IsTrue(oldVolume == newVolume && !ReferenceEquals(oldVolume, newVolume),
                        "Test setup expects a new managed Volume that Unity's == treats as equal to the destroyed one.");

                    var influenceVolumes = new ObservableList<Volume> { oldVolume };
                    var volumesWeights = new List<(Volume volume, float weight)> { (newVolume, 1.0f) };
                    Assert.IsTrue(DebugDisplaySettingsVolume.AreVolumesChanged(influenceVolumes, volumesWeights));
                }
                finally
                {
                    var restored = EditorUtility.EntityIdToObject(goEntityId);
                    if (restored != null)
                        UnityEngine.Object.DestroyImmediate(restored);
                }
            }
          
            // UUM-166034
            [Test]
            public void SelectingAnotherCamera_ClearsInfluenceVolumesOfPreviousCamera()
            {
                var cameraA = new GameObject("CameraA").AddComponent<Camera>();
                var cameraB = new GameObject("CameraB").AddComponent<Camera>();
                var volume = new GameObject("Volume").AddComponent<Volume>();
                var data = new DebugDisplaySettingsVolume();
                try
                {
                    data.selectedCamera = cameraA;
                    data.GetVolumesList().Add(volume);

                    data.selectedCamera = cameraA;
                    Assert.AreEqual(1, data.GetVolumesList().Count);

                    data.selectedCamera = cameraB;
                    Assert.AreEqual(0, data.GetVolumesList().Count);
                }
                finally
                {
                    ((IDebugDisplaySettingsData)data).Reset();
                    Object.DestroyImmediate(volume.gameObject);
                    Object.DestroyImmediate(cameraB.gameObject);
                    Object.DestroyImmediate(cameraA.gameObject);
                }
            }
        }
    }
}
