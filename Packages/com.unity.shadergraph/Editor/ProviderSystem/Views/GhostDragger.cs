using UnityEditor.Experimental.GraphView;
using UnityEditor.ShaderGraph.Drawing;
using UnityEditor.ShaderGraph.Drawing.Views;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    abstract class GhostDragger : Manipulator
    {
        const float kDragThreshold = 8;

        readonly GraphView m_GraphView;

        Vector2 m_PressPosition;
        bool m_Pressed;
        bool m_ActionKey;
        Label m_Ghost;

        private protected GhostDragger(GraphView graphView)
        {
            m_GraphView = graphView;
        }

        private protected virtual TrickleDown pressPhase => TrickleDown.NoTrickleDown;

        private protected abstract bool TryStart(MouseDownEvent evt);

        // What a drop adds, by whether the action key is held: the ghost shows its title, and a drop adds what the ghost last showed.
        private protected abstract string DropTitle(bool actionKey);

        private protected abstract void Drop(Vector2 position, bool actionKey);

        private protected virtual bool AcceptsDropOn(VisualElement picked) => true;

        private protected virtual void Reset()
        {
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<MouseDownEvent>(OnMouseDown, pressPhase);
            target.RegisterCallback<MouseMoveEvent>(OnMouseMove);
            target.RegisterCallback<MouseUpEvent>(OnMouseUp);
            target.RegisterCallback<MouseCaptureOutEvent>(OnMouseCaptureOut);
            target.RegisterCallback<KeyDownEvent>(OnKeyDown);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<MouseDownEvent>(OnMouseDown, pressPhase);
            target.UnregisterCallback<MouseMoveEvent>(OnMouseMove);
            target.UnregisterCallback<MouseUpEvent>(OnMouseUp);
            target.UnregisterCallback<MouseCaptureOutEvent>(OnMouseCaptureOut);
            target.UnregisterCallback<KeyDownEvent>(OnKeyDown);
        }

        void OnMouseDown(MouseDownEvent evt)
        {
            if (evt.button != (int)MouseButton.LeftMouse || !TryStart(evt))
                return;
            if (target.panel?.GetCapturingElement(PointerId.mousePointerId) != null)
            {
                Reset();
                return;
            }

            m_PressPosition = evt.mousePosition;
            m_Pressed = true;
            target.CaptureMouse();
            evt.StopPropagation();
        }

        void OnMouseMove(MouseMoveEvent evt)
        {
            if (!m_Pressed)
                return;

            if (m_Ghost == null)
            {
                if ((evt.mousePosition - m_PressPosition).magnitude < kDragThreshold)
                    return;
                m_Ghost = new Label { pickingMode = PickingMode.Ignore };
                ProviderStyleSheets.Add(m_Ghost, ProviderStyleSheets.kGhostDragger);
                m_Ghost.AddToClassList("sg-node-ghost");
                m_GraphView.Add(m_Ghost);
            }

            m_ActionKey = evt.actionKey;
            m_Ghost.text = DropTitle(m_ActionKey);
            var position = m_GraphView.WorldToLocal(evt.mousePosition);
            m_Ghost.style.left = position.x;
            m_Ghost.style.top = position.y;
            evt.StopPropagation();
        }

        void OnMouseUp(MouseUpEvent evt)
        {
            if (!m_Pressed || evt.button != (int)MouseButton.LeftMouse)
                return;

            var dragged = m_Ghost != null;
            End();
            var picked = m_GraphView.panel?.Pick(evt.mousePosition);
            if (dragged && IsCanvas(picked) && AcceptsDropOn(picked))
                Drop(m_GraphView.contentViewContainer.WorldToLocal(evt.mousePosition), m_ActionKey);
            Reset();
            evt.StopPropagation();
        }

        bool IsCanvas(VisualElement picked) => picked?.GetFirstOfType<GraphView>() == m_GraphView && picked.GetFirstOfType<GraphSubWindow>() == null;

        void OnMouseCaptureOut(MouseCaptureOutEvent evt)
        {
            End();
            Reset();
        }

        void OnKeyDown(KeyDownEvent evt)
        {
            if (!m_Pressed || evt.keyCode != KeyCode.Escape)
                return;

            End();
            Reset();
            evt.StopPropagation();
        }

        void End()
        {
            m_Pressed = false;
            m_Ghost?.RemoveFromHierarchy();
            m_Ghost = null;
            if (target.HasMouseCapture())
                target.ReleaseMouse();
        }
    }
}
