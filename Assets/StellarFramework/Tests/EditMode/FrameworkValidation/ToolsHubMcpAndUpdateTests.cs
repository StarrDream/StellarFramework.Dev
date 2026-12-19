using System.Collections.Generic;
using NUnit.Framework;
using StellarFramework.Editor;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class ToolsHubMcpAndUpdateTests
    {
        [Test]
        public void ToolsHubLocalization_SwitchesLanguageAndTranslatesGroupsAndTitles()
        {
            ToolsHubLanguage original = ToolsHubLocalization.Current;
            try
            {
                ToolsHubLocalization.SetLanguage(ToolsHubLanguage.Chinese);
                Assert.That(ToolsHubLocalization.IsEnglish, Is.False);
                Assert.That(ToolsHubLocalization.T("中文", "English"), Is.EqualTo("中文"));
                Assert.That(ToolsHubLocalization.Group("Start Here"), Is.EqualTo("快速开始"));

                ToolsHubLocalization.SetLanguage(ToolsHubLanguage.English);
                Assert.That(ToolsHubLocalization.IsEnglish, Is.True);
                Assert.That(ToolsHubLocalization.T("中文", "English"), Is.EqualTo("English"));
                Assert.That(ToolsHubLocalization.Group("资源管理"), Is.EqualTo("Resources"));
                Assert.That(ToolsHubLocalization.ModuleTitle("Stellar MCP 服务"), Is.EqualTo("Stellar MCP Server"));
            }
            finally
            {
                ToolsHubLocalization.SetLanguage(original);
            }
        }

        [Test]
        public void StellarUpdateService_ComparesSemVerAndParsesGitHubReleaseJson()
        {
            Assert.That(StellarUpdateService.CompareSemVer("v2.1.0", "2.0.0"), Is.GreaterThan(0));
            Assert.That(StellarUpdateService.CompareSemVer("2.1.0", "v2.1.0"), Is.EqualTo(0));
            Assert.That(StellarUpdateService.CompareSemVer("2.0.9", "2.1.0"), Is.LessThan(0));
            Assert.That(StellarUpdateService.CompareSemVer("2.1.0", "2.1.0-rc.1"), Is.GreaterThan(0));

            Assert.That(
                StellarUpdateService.BuildUpmInstallUrl("2.1.0"),
                Is.EqualTo("https://github.com/StarrDream/StellarFramework.git?path=/Assets/StellarFramework#v2.1.0"));

            const string sampleJson = "{\"tag_name\":\"v2.2.0\",\"name\":\"StellarFramework v2.2.0\",\"html_url\":\"https://github.com/StarrDream/StellarFramework/releases/tag/v2.2.0\",\"published_at\":\"2026-12-20T00:00:00Z\"}";
            FrameworkReleaseInfo info = StellarUpdateService.ParseGitHubLatestReleaseJson(sampleJson);
            Assert.That(info, Is.Not.Null);
            Assert.That(info.TagName, Is.EqualTo("v2.2.0"));
            Assert.That(info.Version, Is.EqualTo("2.2.0"));
            Assert.That(info.ReleaseName, Is.EqualTo("StellarFramework v2.2.0"));
        }

        [Test]
        public void StellarMcpJson_RoundTripsNestedPayloads()
        {
            var payload = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", 42 },
                { "ok", true },
                { "items", new List<object> { "alpha", "beta\"quote", 3 } }
            };

            string serialized = StellarMcpJson.Serialize(payload);
            var parsed = StellarMcpJson.Deserialize(serialized) as Dictionary<string, object>;
            Assert.That(parsed, Is.Not.Null);
            Assert.That(parsed["jsonrpc"], Is.EqualTo("2.0"));
            Assert.That((long)parsed["id"], Is.EqualTo(42L));
            Assert.That(parsed["ok"], Is.EqualTo(true));
            var items = parsed["items"] as List<object>;
            Assert.That(items, Is.Not.Null);
            Assert.That(items.Count, Is.EqualTo(3));
            Assert.That(items[1], Is.EqualTo("beta\"quote"));
        }

        [Test]
        public void StellarMcpTools_RespectsReadOnlyModeAndExecutesInspectionTools()
        {
            bool originalReadOnly = StellarMcpSettings.ReadOnlyMode;
            bool originalInspection = StellarMcpSettings.EnableInspectionTools;
            bool originalActions = StellarMcpSettings.EnableActionTools;
            try
            {
                StellarMcpSettings.EnableInspectionTools = true;
                StellarMcpSettings.EnableActionTools = true;
                StellarMcpSettings.ReadOnlyMode = true;

                StellarMcpToolDescriptor writeTool = StellarMcpTools.FindTool("scaffold_msv_module");
                Assert.That(writeTool, Is.Not.Null);
                Assert.That(StellarMcpTools.CanExecute(writeTool, out string reason), Is.False);
                Assert.That(reason, Does.Contain("Read-Only"));

                StellarMcpToolDescriptor infoTool = StellarMcpTools.FindTool("get_framework_info");
                Assert.That(infoTool, Is.Not.Null);
                Assert.That(StellarMcpTools.CanExecute(infoTool, out _), Is.True);
                var result = infoTool.Handler(new Dictionary<string, object>()) as Dictionary<string, object>;
                Assert.That(result, Is.Not.Null);
                Assert.That(result["framework"], Is.EqualTo("StellarFramework"));

                Assert.That(StellarMcpSettings.DefaultPort, Is.EqualTo(10010));
                Assert.That(StellarMcpSettings.MinPort, Is.EqualTo(10010));
                Assert.That(StellarMcpSettings.MaxPort, Is.EqualTo(10019));
                Assert.That(StellarMcpTools.FindTool("generate_uikit_binding"), Is.Not.Null);
                Assert.That(StellarMcpTools.FindTool("generate_singleton_registry"), Is.Not.Null);
                Assert.That(StellarMcpTools.FindTool("generate_asset_map"), Is.Not.Null);
                Assert.That(StellarMcpTools.FindTool("inspect_runtime_kits"), Is.Not.Null);
                Assert.That(StellarMcpTools.FindTool("invoke_runtime_kit"), Is.Not.Null);
            }
            finally
            {
                StellarMcpSettings.ReadOnlyMode = originalReadOnly;
                StellarMcpSettings.EnableInspectionTools = originalInspection;
                StellarMcpSettings.EnableActionTools = originalActions;
            }
        }

        [Test]
        public void ToolsHubOrderSettings_MovesAndPersistsCustomGroupOrder()
        {
            string[] groups = { "Start Here", "资源管理", "框架核心" };
            try
            {
                ToolsHubOrderSettings.ResetAll(groups);
                Assert.That(ToolsHubOrderSettings.MoveGroup(groups, "框架核心", -1), Is.True);
                List<string> sorted = ToolsHubOrderSettings.SortGroups(groups, g => System.Array.IndexOf(groups, g));
                Assert.That(sorted[1], Is.EqualTo("框架核心"));
                Assert.That(sorted[2], Is.EqualTo("资源管理"));
            }
            finally
            {
                ToolsHubOrderSettings.ResetAll(groups);
            }
        }
    }
}
