using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal.Tests
{
    class AutomaticExposureUtilityTests
    {
        // A Scene view with Always Refresh repaints with the same Time.frameCount and Time.deltaTime until the edit mode
        // player loop runs.
        [Description("Edit mode adapts by 0.033 s per render, whether or not the frame changed since the last measurement.")]
        [TestCase(5)]
        [TestCase(4)]
        public void GetAdaptationDeltaTime_EditMode_AdaptsByFixedTimePerRender(int lastMeasuredFrame)
        {
            Assert.That(AutomaticExposurePass.GetAdaptationDeltaTime(isPlaying: false, lastMeasuredFrame, frameCount: 5, frameDeltaTime: 0.333f), Is.EqualTo(0.033f));
        }

        [Description("The measurement samples a grid with the aspect ratio of the camera target and at most 128 texels on its longer side.")]
        [TestCase(1920, 1080, 128, 72)]
        [TestCase(1080, 1920, 72, 128)]
        [TestCase(2560, 1080, 128, 54)]
        [TestCase(64, 64, 64, 64)]
        [TestCase(4000, 3, 128, 1)]
        public void GetGridSize_KeepsAspectRatio(int targetWidth, int targetHeight, int gridWidth, int gridHeight)
        {
            Assert.That(AutomaticExposurePass.GetGridSize(targetWidth, targetHeight), Is.EqualTo(new Vector2Int(gridWidth, gridHeight)));
        }

        [Description("Values that round to zero print without a minus sign.")]
        [Test]
        public void FormatEV_NearZero_HasNoMinusSign()
        {
            Assert.That(ExposureDebugViewPass.FormatEV(-0.01f), Is.EqualTo("0.0"));
        }

        [Description("Every reason that keeps automatic exposure from measuring has a status message.")]
        [Test]
        public void GetStatus_EveryInactiveReason_HasMessage()
        {
            foreach (AutomaticExposurePass.InactiveReason reason in System.Enum.GetValues(typeof(AutomaticExposurePass.InactiveReason)))
            {
                var info = new ExposureDebugInfo { useExposure = true, inactiveReason = reason };
                string status = info.GetStatus();
                if (reason == AutomaticExposurePass.InactiveReason.None)
                    Assert.That(status, Is.Empty);
                else
                    Assert.That(status, Does.EndWith("."), reason.ToString());
            }
        }

        [Description("The readout text wraps long status messages, so every row fits in the panel.")]
        [Test]
        public void BuildRows_LongStatus_FitsPanel()
        {
            var info = new ExposureDebugInfo
            {
                useExposure = true,
                mode = ExposureVolume.Mode.Automatic,
                inactiveReason = AutomaticExposurePass.InactiveReason.TileOnlyRenderer,
            };
            var rows = new List<ExposureDebugViewPass.ExposureDebugTextRow>();

            ExposureDebugViewPass.BuildRows(info, true, false, rows);

            Assert.That(rows.Count, Is.GreaterThan(3));
            foreach (var row in rows)
            {
                Assert.That(row.text.Length, Is.LessThanOrEqualTo(48), row.text);
            }
        }

        [Description("While automatic exposure measures, the panel shows the measured exposure above the target, which is the measured exposure minus the compensation.")]
        [Test]
        public void BuildRows_Measuring_ShowsMeasuredAboveTarget()
        {
            var info = new ExposureDebugInfo
            {
                useExposure = true,
                mode = ExposureVolume.Mode.Automatic,
            };
            var rows = new List<ExposureDebugViewPass.ExposureDebugTextRow>();

            ExposureDebugViewPass.BuildRows(info, true, true, rows);

            int measured = rows.FindIndex(row => row.text.StartsWith("Measured EV100"));
            int target = rows.FindIndex(row => row.text.StartsWith("Target EV100"));
            Assert.That(measured, Is.GreaterThanOrEqualTo(0));
            Assert.That(measured, Is.LessThan(target));
        }
    }
}
