using System.Collections.Generic;
using System.ComponentModel;
using Unity.ProjectAuditor.Editor;
using UnityEditor.Rendering.Converter;
using UnityEngine.UIElements;

namespace UnityEditor.Rendering.Universal.ProjectAuditor
{
    [Category("Other")]
    class OffByPiMigrationAnalyzer : IRenderingSettingsAnalyzer
    {
        internal const string URP0404 = nameof(URP0404);

        public Descriptor Descriptor { get; } = new Descriptor(
            URP0404,
            "URP: Lighting: Scenes or sky materials are not migrated to Off-by-Pi",
            Areas.Upgrade,
            "URP's lighting no longer scales by an extra factor of PI. One or more scenes or Skybox materials in the project are not migrated, so if they were authored for the old lighting, environment lighting, fog, reflections and skies can look brighter than before. Migrating them is optional: the converters change the lighting and sky exposure values of these assets.",
            "To keep the previous look, run the Off-by-Pi converters via Window > Rendering > Render Pipeline Converter and review the results. To keep the new look, ignore this issue."
        )
        {
            Fixer = OpenRenderPipelineConverter,
            FixerLabel = "Open Converter",
            DefaultSeverity = Severity.Moderate,
        };

        public IEnumerable<RenderingSettingsIssue> EnumerateIssues()
        {
            if (HasUnmigratedItems(new OffByPiEnvironmentConverter()) || HasUnmigratedItems(new OffByPiSkyMaterialConverter()))
                yield return new RenderingSettingsIssue(URP0404);
        }

        static bool HasUnmigratedItems(IRenderPipelineConverter converter)
        {
            if (!converter.isEnabled)
                return false;

            var found = false;
            converter.Scan(items => found = items is { Count: > 0 });
            return found;
        }

        static bool OpenRenderPipelineConverter(ReportItem issue, AnalysisParams analysisParams)
        {
            RenderPipelineConvertersEditor.ShowWindow();
            SelectOffByPiTab(EditorWindow.GetWindow<RenderPipelineConvertersEditor>());

            return false;
        }

        static void SelectOffByPiTab(RenderPipelineConvertersEditor window)
        {
            var tabView = window.rootVisualElement.Q<TabView>("conversionsTabView");
            if (tabView == null)
                return;

            var category = RenderPipelineConvertersEditor.CategorizeConverters()
                .Find(c => c.children.Exists(child => child.data.type == typeof(OffByPiEnvironmentConverter)));
            if (category == null)
                return;

            var tab = tabView.Query<Tab>().Where(t => t.label == category.name).First();
            if (tab != null)
                tabView.activeTab = tab;
        }
    }
}
