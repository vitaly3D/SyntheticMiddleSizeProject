using System;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    [Serializable]
    [UseWithContext(typeof(BaseGtkContextNode))]
    class BaseGtkBlockNode : BlockNode, IBaseGtkNode
    {
        [SerializeField, HideInInspector]
        BaseGtkBackingNode m_Backing = new();

        BaseGtkBackingNode IBaseGtkNode.Backing => m_Backing;

        protected override void OnDefineOptions(IOptionDefinitionContext context) => ((IBaseGtkNode)this).DefineOptions(context);

        protected override void OnDefinePorts(IPortDefinitionContext context) => ((IBaseGtkNode)this).DefinePorts(context);
    }
}
