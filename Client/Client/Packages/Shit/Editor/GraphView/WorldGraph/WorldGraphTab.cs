using Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityTrace;
using Toolbar = UnityEditor.UIElements.Toolbar;
using ToolbarButton = UnityEditor.UIElements.ToolbarButton;

namespace Shit.Editor
{
    internal sealed class WorldGraphTab : IGraphViewTab
    {
        public string Title => "WorldGraph";
        public VisualElement CreateContent() => new Page();

        private sealed class Page : VisualElement
        {
            private readonly WorldGraphView graph = new WorldGraphView { name = "world-graph-view" };
            private readonly Label summary = new Label();
            private readonly ToolbarButton frame;
            private STree displayedWorld;
            private bool refreshRequested;

            public Page()
            {
                style.flexGrow = 1;
                var toolbar = new Toolbar();
                summary.style.flexGrow = 1;
                summary.style.marginLeft = 8;
                summary.style.unityTextAlign = TextAnchor.MiddleLeft;
                toolbar.Add(summary);
                toolbar.Add(new ToolbarButton(Refresh) { text = "刷新" });
                frame = new ToolbarButton(() => graph.FrameAll()) { text = "适配画布" };
                toolbar.Add(frame);
                Add(toolbar);
                graph.style.flexGrow = 1;
                Add(graph);
                RegisterCallback<AttachToPanelEvent>(Attach);
                RegisterCallback<DetachFromPanelEvent>(Detach);
            }

            private void Attach(AttachToPanelEvent evt)
            {
                if (evt.target != this) return;
                WorldGraphAccessTrace.Subscribe();
                SObject.objChange += RequestRefresh;
                EditorApplication.update += CheckWorld;
                Refresh();
            }

            private void Detach(DetachFromPanelEvent evt)
            {
                if (evt.target != this) return;
                EditorApplication.update -= CheckWorld;
                SObject.objChange -= RequestRefresh;
                WorldGraphAccessTrace.Unsubscribe();
                displayedWorld = null;
                graph.Dispose();
            }

            private void RequestRefresh() => refreshRequested = true;

            // The game timer can stop as the World closes, before it dispatches an object change.
            private void CheckWorld()
            {
                if (refreshRequested || !ReferenceEquals(CurrentWorld.root, displayedWorld))
                    Refresh();
            }

            private static (STree root, IWorldGraphData data) CurrentWorld => WorldGraphAccessTrace.ReadRoot?.Invoke() ?? default;

            private void Refresh()
            {
                refreshRequested = false;
                var current = CurrentWorld;
                displayedWorld = current.root;
                if (displayedWorld == null)
                    graph.ClearGraph();
                else
                    graph.BuildFromRoot(new object[] { displayedWorld, current.data });
                summary.text = displayedWorld == null ? "暂无 World 实例" : $"{graph.NodeCount} 个节点";
                frame.SetEnabled(graph.NodeCount > 0);
            }
        }
    }
}
