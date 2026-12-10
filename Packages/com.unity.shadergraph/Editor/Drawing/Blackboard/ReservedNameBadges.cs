using UnityEditor.Experimental.GraphView;
using UnityEditor.ShaderGraph.Internal;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing
{
    static class ReservedNameBadges
    {
        const string k_BadgeName = "reserved-name-badge";

        // Runs with every graph change in the mode, so the reserved names are gathered once and a message is only made for a conflict.
        internal static void Update(SGBlackboard blackboard, GraphData graph)
        {
            var reserved = graph.reservedReferenceNames;
            blackboard.Query<SGBlackboardField>().ForEach(field =>
            {
                var conflict = field.userData is ShaderInput input && reserved.Contains(input.referenceName) ? graph.ReservedNameConflict(input) : null;
                var badge = field.Q<IconBadge>(k_BadgeName);
                if (badge?.badgeText == conflict)
                    return;
                badge?.Detach();
                badge?.RemoveFromHierarchy();
                if (conflict == null)
                    return;
                badge = InternalBridge.IconBadge.CreateError(conflict);
                badge.name = k_BadgeName;
                field.Add(badge);
                badge.AttachTo(field, SpriteAlignment.RightCenter);
            });
        }
    }
}
