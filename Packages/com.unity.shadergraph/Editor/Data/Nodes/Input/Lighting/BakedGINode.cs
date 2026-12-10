using System.Linq;
using UnityEngine;
using UnityEditor.Graphing;
using UnityEditor.ShaderGraph.Drawing.Controls;
using UnityEditor.ShaderGraph.Internal;

namespace UnityEditor.ShaderGraph
{
    [FormerName("UnityEditor.ShaderGraph.BakedGAbstractMaterialNode")]
    [FormerName("UnityEditor.ShaderGraph.LightProbeNode")]
    [Title("Input", "Lighting", "Baked GI")]
    class BakedGINode : AbstractMaterialNode, IGeneratesBodyCode, IMayRequirePixelPosition, IMayRequirePosition, IMayRequireNormal, IMayRequireMeshUV
    {
        public override bool hasPreview { get { return false; } }

        public BakedGINode()
        {
            name = "Baked GI";
            synonyms = new string[] { "global illumination" };
            UpdateNodeAfterDeserialization();
        }

        [SerializeField]
        private bool m_ApplyScaling = true;

        [ToggleControl("Apply Lightmap Scaling")]
        public ToggleData applyScaling
        {
            get { return new ToggleData(m_ApplyScaling); }
            set
            {
                if (m_ApplyScaling == value.isOn)
                    return;
                m_ApplyScaling = value.isOn;
                Dirty(ModificationScope.Node);
            }
        }

        const int kNormalWSInputSlotId = 0;
        const string kNormalWSInputSlotName = "NormalWS";

        const int kOutputSlotId = 1;
        const string kOutputSlotName = "Out";

        const int kPositionWSInputSlotId = 2;
        const string kPositionWSInputSlotName = "PositionWS";

        const int kStaticUVInputSlotId = 3;
        const string kStaticUVInputSlotName = "StaticUV";

        // Slot of the removed Dynamic UV port, still present in graphs saved before Enlighten realtime GI removal.
        const int kRemovedDynamicUVInputSlotId = 4;

        internal const string kDynamicUVRemovedWarning = "The Baked GI node's Dynamic UV port is removed because Enlighten Realtime Global Illumination is removed. Any edges connected to it have been removed.";

        public sealed override void UpdateNodeAfterDeserialization()
        {
            // Input
            AddSlot(new NormalMaterialSlot(kNormalWSInputSlotId, kNormalWSInputSlotName, kNormalWSInputSlotName, CoordinateSpace.World));
            AddSlot(new PositionMaterialSlot(kPositionWSInputSlotId, kPositionWSInputSlotName, kPositionWSInputSlotName, CoordinateSpace.World));
            AddSlot(new UVMaterialSlot(kStaticUVInputSlotId, kStaticUVInputSlotName, kStaticUVInputSlotName, UVChannel.UV1));

            // Output
            AddSlot(new Vector3MaterialSlot(kOutputSlotId, kOutputSlotName, kOutputSlotName, SlotType.Output, Vector3.zero));

            RemoveDynamicUVSlot();

            RemoveSlotsNameNotMatching(new[]
            {
                // Input
                kNormalWSInputSlotId,
                kPositionWSInputSlotId,
                kStaticUVInputSlotId,

                // Output
                kOutputSlotId,
            });
        }

        void RemoveDynamicUVSlot()
        {
            if (FindSlot<MaterialSlot>(kRemovedDynamicUVInputSlotId) == null)
                return;

            // The edge lookup is not built yet here; GraphData.CleanupGraph removes the orphaned edges later.
            if (owner != null && owner.edges.Any(e => e.inputSlot.node == this && e.inputSlot.slotId == kRemovedDynamicUVInputSlotId))
                Debug.LogWarning(kDynamicUVRemovedWarning);

            RemoveSlot(kRemovedDynamicUVInputSlotId);
        }

        public void GenerateNodeCode(ShaderStringBuilder sb, GenerationMode generationMode)
        {
            if (generationMode == GenerationMode.ForReals || generationMode == GenerationMode.VFX)
            {
                // The macro keeps its unused dynamic lightmap UV parameter for source compatibility.
                sb.AppendLine("$precision3 {5} = SHADERGRAPH_BAKED_GI({0}, {1}, IN.{2}.xy, {3}, $precision2(0, 0), {4});",
                    GetSlotValue(kPositionWSInputSlotId, generationMode),
                    GetSlotValue(kNormalWSInputSlotId, generationMode),
                    ShaderGeneratorNames.PixelPosition,
                    GetSlotValue(kStaticUVInputSlotId, generationMode),
                    applyScaling.isOn ? "true" : "false",
                    GetVariableNameForSlot(kOutputSlotId));
            }
            else
            {
                // Output zeros
                sb.AppendLine("$precision3 {0} = 0.0;",
                    GetVariableNameForSlot(kOutputSlotId));
            }
        }

        public bool RequiresPixelPosition(ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return true; // needed for APV sampling noise when TAA is used
        }

        public NeededCoordinateSpace RequiresPosition(ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return FindSlot<PositionMaterialSlot>(kPositionWSInputSlotId).RequiresPosition();
        }

        public NeededCoordinateSpace RequiresNormal(ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return FindSlot<NormalMaterialSlot>(kNormalWSInputSlotId).RequiresNormal();
        }

        public bool RequiresMeshUV(UVChannel channel, ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return FindSlot<UVMaterialSlot>(kStaticUVInputSlotId).RequiresMeshUV(channel);
        }
    }
}
