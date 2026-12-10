using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using Unity.GraphToolkit.Editor.Implementation;
using UnityEngine.UIElements;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    // This class was added to support displaying custom contextual actions.
    // Expected to go away when it is possible to do so with the public API.
    class BaseGtkGraphView : GraphView
    {
        public BaseGtkGraphView(EditorWindow window, GraphTool graphTool, string graphViewName, GraphRootViewModel graphViewModel, ViewSelection viewSelection)
            : base(window, graphTool, graphViewName, graphViewModel, viewSelection) { }
    }
}
