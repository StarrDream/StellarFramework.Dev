using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StellarFramework.Audio;
using StellarFramework.Bindable;
using StellarFramework.Editor.Modules;
using StellarFramework.Localization.ResKit;
using StellarFramework.Localization.UnityUGUI;
using StellarFramework.Pool;
using StellarFramework.Res;
using StellarFramework.Settings;
using StellarFramework.UI;
using UnityEngine;

namespace StellarFramework.Tests.FrameworkValidation.Policies
{
    public sealed class M4AndM5OnboardingAndSkillsPolicyTests
    {
        private static readonly string[] RequiredSkillNames =
        {
            "stellarframework-core",
            "stellarframework-ui",
            "stellarframework-resources-hotupdate",
            "stellarframework-gameplay-services",
            "stellarframework-integration-and-security",
            "stellarframework-setup-and-diagnostics"
        };

        private static readonly string[] RequiredSkillScripts =
        {
            "stellarframework-core/scripts/inspect_project.py",
            "stellarframework-core/scripts/scaffold_module.py",
            "stellarframework-core/scripts/audit_framework_usage.py",
            "stellarframework-ui/scripts/uikit_helper.py",
            "stellarframework-ui/scripts/ui_adaptation_localization_helper.py",
            "stellarframework-resources-hotupdate/scripts/reskit_helper.py",
            "stellarframework-gameplay-services/scripts/httpkit_helper.py",
            "stellarframework-gameplay-services/scripts/data_kits_helper.py",
            "stellarframework-gameplay-services/scripts/runtime_kits_helper.py",
            "stellarframework-integration-and-security/scripts/security_and_integration_audit.py",
            "stellarframework-setup-and-diagnostics/scripts/unity_control.py"
        };

        [Serializable]
        private sealed class SimplePlayerSave
        {
            public int Level;
            public string Name;
        }

        [Test]
        public void SaveKitRegisterSimple_CapturesAndRestoresWithoutCustomSectionClass()
        {
            string slot = "simple-" + Guid.NewGuid().ToString("N");
            var storage = new InMemorySaveStorage();
            try
            {
                SaveKit.Initialize(builder => builder
                    .UseStorage(storage)
                    .SetApplicationVersion("2.0.0"));

                int level = 12;
                string playerName = "Captain";
                bool registered = SaveKit.RegisterSimple(
                    "simple_player",
                    () => new SimplePlayerSave { Level = level, Name = playerName },
                    loaded =>
                    {
                        level = loaded.Level;
                        playerName = loaded.Name;
                    });
                Assert.That(registered, Is.True);

                SaveResult saveResult = SaveKit.SaveAsync(slot).GetAwaiter().GetResult();
                Assert.That(saveResult.IsSuccess, Is.True, saveResult.ErrorMessage);

                level = 0;
                playerName = string.Empty;

                SaveResult loadResult = SaveKit.LoadAsync(slot).GetAwaiter().GetResult();
                Assert.That(loadResult.IsSuccess, Is.True, loadResult.ErrorMessage);
                Assert.That(level, Is.EqualTo(12));
                Assert.That(playerName, Is.EqualTo("Captain"));
            }
            finally
            {
                SaveKit.Initialize();
            }
        }

        private sealed class InMemorySettingsStorage : ISettingsStorage
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
            public bool TryLoad(string key, out string rawValue) => _values.TryGetValue(key, out rawValue);
            public void Save(string key, string rawValue) => _values[key] = rawValue;
            public void Delete(string key) => _values.Remove(key);
            public void Flush() { }
        }

        [Test]
        public void SettingsManager_DefaultProvidersInstallAndInitializeCleanly()
        {
            var manager = new SettingsManager();
            manager.Configure(new InMemorySettingsStorage());
            manager.InstallDefaultProviders(new DefaultSettingsInstallOptions());
            manager.Init();

            Assert.That(manager.IsInitialized, Is.True);
            Assert.That(manager.GetPages().Count, Is.GreaterThan(0));
            Assert.That(typeof(SettingsKit).GetMethod("QuickStart", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
        }

        [Test]
        public void ProjectSetupScaffolder_RejectsUnsafePathsAndInvalidIdentifiers()
        {
            Assert.That(
                ProjectSetupScaffolder.TryValidateOptions(
                    new ProjectSetupOptions { ProjectName = "123Bad", RootNamespace = "Game", OutputFolder = "Assets/Code" },
                    out _,
                    out _),
                Is.False);

            Assert.That(
                ProjectSetupScaffolder.TryValidateOptions(
                    new ProjectSetupOptions { ProjectName = "Demo", RootNamespace = "Game", OutputFolder = "Packages/Escape" },
                    out _,
                    out _),
                Is.False);

            Assert.That(
                ProjectSetupScaffolder.TryValidateOptions(
                    new ProjectSetupOptions { ProjectName = "Demo", RootNamespace = "Game", OutputFolder = "Assets/../Outside" },
                    out _,
                    out _),
                Is.False);

            Assert.That(
                ProjectSetupScaffolder.TryValidateOptions(
                    new ProjectSetupOptions { ProjectName = "Demo", RootNamespace = "Game", OutputFolder = Path.GetTempPath() },
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void ProjectSetupScaffolder_GeneratesValidGoldenPathScriptsNonDestructively()
        {
            string tempProjectRoot = Path.Combine(Path.GetTempPath(), "sf-scaffold-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempProjectRoot);
            try
            {
                var options = new ProjectSetupOptions
                {
                    ProjectName = "StarQuest",
                    RootNamespace = "Studio.StarQuest",
                    OutputFolder = "Assets/_Project/Scripts/Bootstrap",
                    IncludeHomePanel = true,
                    UseHotUpdateTemplate = true,
                    OverwriteExisting = false
                };

                ProjectSetupResult firstRun = ProjectSetupScaffolder.WriteToProject(options, tempProjectRoot, refreshAssetDatabase: false);
                Assert.That(firstRun.Success, Is.True, firstRun.ErrorMessage);
                Assert.That(firstRun.CreatedFiles.Count, Is.EqualTo(3));
                Assert.That(firstRun.SkippedFiles, Is.Empty);

                string appSource = File.ReadAllText(Path.Combine(tempProjectRoot, "Assets/_Project/Scripts/Bootstrap/StarQuestApp.cs"));
                string bootSource = File.ReadAllText(Path.Combine(tempProjectRoot, "Assets/_Project/Scripts/Bootstrap/StarQuestBootstrap.cs"));
                string panelSource = File.ReadAllText(Path.Combine(tempProjectRoot, "Assets/_Project/Scripts/Bootstrap/StarQuestHomePanel.cs"));

                Assert.That(appSource, Does.Contain("Architecture<StarQuestApp>"));
                Assert.That(appSource, Does.Contain("protected override void InitModules()"));
                Assert.That(appSource, Does.Contain("IReadOnlyBindableProperty<int>"));
                Assert.That(bootSource, Does.Contain(": StellarBootstrapBase"));
                Assert.That(bootSource, Does.Contain("OnCreateAndInitArchitecture()"));
                Assert.That(panelSource, Does.Contain(": StellarUIPanel"));
                Assert.That(panelSource, Does.Contain("public override IReadOnlyArchitecture Architecture"));
                Assert.That(panelSource, Does.Contain("RegisterCleanup("));

                ProjectSetupResult secondRun = ProjectSetupScaffolder.WriteToProject(options, tempProjectRoot, refreshAssetDatabase: false);
                Assert.That(secondRun.Success, Is.True);
                Assert.That(secondRun.CreatedFiles, Is.Empty);
                Assert.That(secondRun.SkippedFiles.Count, Is.EqualTo(3));

                options.OverwriteExisting = true;
                ProjectSetupResult thirdRun = ProjectSetupScaffolder.WriteToProject(options, tempProjectRoot, refreshAssetDatabase: false);
                Assert.That(thirdRun.Success, Is.True);
                Assert.That(thirdRun.CreatedFiles.Count, Is.EqualTo(3));
            }
            finally
            {
                if (Directory.Exists(tempProjectRoot))
                {
                    Directory.Delete(tempProjectRoot, true);
                }
            }
        }

        [Test]
        public void AllSixModularAiSkillsAndScriptsExistWithValidFrontmatterAndParity()
        {
            string projectRoot = GetProjectRoot();
            string agentsTemplatePath = Path.Combine(projectRoot, "Tools/RepositoryPublisher/Templates/StellarFramework.AGENTS.md");
            Assert.That(File.Exists(agentsTemplatePath), Is.True, "Consumer AGENTS.md template is missing.");
            string agentsTemplate = File.ReadAllText(agentsTemplatePath);
            string bundledRoot = Path.Combine(projectRoot, "Assets/StellarFramework/Editor/StellarToolsHub/AISkills");

            foreach (string skillName in RequiredSkillNames)
            {
                string skillPath = Path.Combine(projectRoot, ".agents", "skills", skillName, "SKILL.md");
                Assert.That(File.Exists(skillPath), Is.True, $"Skill file missing: {skillPath}");

                string content = File.ReadAllText(skillPath);
                Assert.That(content.StartsWith("---", StringComparison.Ordinal), Is.True, $"Missing YAML frontmatter in {skillName}");
                Assert.That(content, Does.Contain($"name: {skillName}"), $"Frontmatter name mismatch in {skillName}");
                Assert.That(content, Does.Contain("description:"), $"Frontmatter description missing in {skillName}");
                Assert.That(content.Length, Is.GreaterThan(600), $"Skill content unexpectedly short in {skillName}");
                Assert.That(agentsTemplate, Does.Contain(skillName), $"Consumer AGENTS.md template does not link {skillName}");

                string bundledSkillPath = Path.Combine(bundledRoot, skillName, "SKILL.md");
                Assert.That(File.Exists(bundledSkillPath), Is.True, $"Bundled Skill file missing: {bundledSkillPath}");
                Assert.That(File.ReadAllText(bundledSkillPath), Is.EqualTo(content), $"Bundled SKILL.md out of sync for {skillName}");
            }

            foreach (string relScript in RequiredSkillScripts)
            {
                string sourceScript = Path.Combine(projectRoot, ".agents", "skills", relScript.Replace('/', Path.DirectorySeparatorChar));
                string bundledScript = Path.Combine(bundledRoot, relScript.Replace('/', Path.DirectorySeparatorChar));
                Assert.That(File.Exists(sourceScript), Is.True, $"Skill control script missing: {sourceScript}");
                Assert.That(File.Exists(bundledScript), Is.True, $"Bundled skill control script missing: {bundledScript}");
                Assert.That(File.ReadAllText(bundledScript), Is.EqualTo(File.ReadAllText(sourceScript)), $"Bundled script out of sync: {relScript}");
            }
        }

        [Test]
        public void PublisherAndValidatorShipAllModularAiSkillsAndConsumerAgentsMd()
        {
            string projectRoot = GetProjectRoot();
            string releaseCatalog = File.ReadAllText(Path.Combine(projectRoot, "Assets/StellarFramework/KitCatalog/RepositoryReleaseCatalog.json"));
            string publisher = File.ReadAllText(Path.Combine(projectRoot, "Tools/RepositoryPublisher/publish_repositories.py"));
            string validator = File.ReadAllText(Path.Combine(projectRoot, "Tools/RepositoryPublisher/validate_release_tree.py"));

            foreach (string skillName in RequiredSkillNames)
            {
                Assert.That(releaseCatalog, Does.Contain($".agents/skills/{skillName}"));
                Assert.That(validator, Does.Contain($".agents/skills/{skillName}/SKILL.md"));
            }

            foreach (string relScript in RequiredSkillScripts)
            {
                Assert.That(validator, Does.Contain($".agents/skills/{relScript}"), $"Validator missing required script: {relScript}");
            }

            Assert.That(publisher, Does.Contain("GENERAL_AGENTS_TEMPLATE"));
            Assert.That(publisher, Does.Contain("\"AGENTS.md\""));
            Assert.That(validator, Does.Contain("\"AGENTS.md\""));
        }

        [Test]
        public void AiSkillsAntiDrift_EveryReferenced20ApiAndCatalogIdActuallyExists()
        {
            // Verify core 2.0 public types & methods cited by the 5 AI skills exist in compiled assemblies.
            Assert.That(typeof(StellarBootstrapBase), Is.Not.Null);
            Assert.That(typeof(StellarUIPanel), Is.Not.Null);
            Assert.That(typeof(UISubViewBase), Is.Not.Null);
            Assert.That(typeof(IHttpInterceptor), Is.Not.Null);
            Assert.That(typeof(HttpRetryPolicy), Is.Not.Null);
            Assert.That(typeof(HttpErrorKind), Is.Not.Null);
            Assert.That(typeof(HttpRequestContext), Is.Not.Null);
            Assert.That(typeof(AudioHandle), Is.Not.Null);
            Assert.That(typeof(AudioPlayOptions), Is.Not.Null);
            Assert.That(typeof(GameObjectPool), Is.Not.Null);
            Assert.That(typeof(RollingFileLogSink), Is.Not.Null);
            Assert.That(typeof(ConfigTable<,>), Is.Not.Null);
            Assert.That(typeof(JsonConfigTableLoader), Is.Not.Null);
            Assert.That(typeof(ResKitConfigTextSource), Is.Not.Null);
            Assert.That(typeof(LocalizedImageView), Is.Not.Null);
            Assert.That(typeof(ResKitLocalizedImageView), Is.Not.Null);
            Assert.That(typeof(IReadOnlyBindableList<>), Is.Not.Null);
            Assert.That(typeof(IReadOnlyBindableDictionary<,>), Is.Not.Null);
            Assert.That(typeof(ProjectSetupScaffolder), Is.Not.Null);

            Assert.That(typeof(ResKit).GetMethod("RegisterLoader", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(ResKit).GetMethod("UnregisterLoader", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(HttpKit).GetMethod("Logout", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(HttpKit).GetMethod("TryRefreshAuthToken", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(HttpKit).GetMethod("IsValidAuthToken", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(SaveKit).GetMethod("RegisterSimple", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
            Assert.That(typeof(SettingsKit).GetMethod("QuickStart", BindingFlags.Public | BindingFlags.Static), Is.Not.Null);

            // Verify preset IDs & profile IDs mentioned in skills exist in KitDistributionCatalog.json.
            string catalogText = File.ReadAllText(Path.Combine(GetProjectRoot(), "Assets/StellarFramework/KitCatalog/KitDistributionCatalog.json"));
            string[] referencedCatalogIds =
            {
                "preset.starter",
                "preset.standard-game",
                "preset.online-hotupdate",
                "uiadaptation.core",
                "uiadaptation.tools",
                "httpkit",
                "httpkit.ugui",
                "reskit.yooasset.tools",
                "localizationkit.tmp",
                "localizationkit.reskit",
                "configkit.reskit"
            };

            foreach (string id in referencedCatalogIds)
            {
                Assert.That(catalogText, Does.Contain($"\"id\": \"{id}\""), $"Catalog ID cited by Skills not found: {id}");
            }
        }

        [Test]
        public void ToolsHubCoreProfileExportsProjectSetupAndAiSkillsWithoutWorldFrameworkLeak()
        {
            string catalogText = File.ReadAllText(Path.Combine(GetProjectRoot(), "Assets/StellarFramework/KitCatalog/KitDistributionCatalog.json"));
            Assert.That(catalogText, Does.Contain("Assets/StellarFramework/Editor/StellarToolsHub/Modules/ProjectSetupHubModule.cs"));
            Assert.That(catalogText, Does.Contain("Assets/StellarFramework/Editor/StellarToolsHub/Modules/AiSkillsHubModule.cs"));
            Assert.That(catalogText, Does.Contain("Assets/StellarFramework/Editor/StellarToolsHub/AISkills"));
            Assert.That(catalogText, Does.Contain("Assets/StellarFramework/FrameworkDoc/00-Overview/快速开始.md"));
            Assert.That(catalogText, Does.Not.Contain("\"Assets/StellarFramework/FrameworkDoc/04-ToolsHub\""));
        }

        [Test]
        public void AiSkillsDeployer_DeploysAllSixSkillsElevenScriptsAndAgentsMdIntoConsumerRoot()
        {
            string tempProject = Path.Combine(Path.GetTempPath(), "sf-ai-deploy-" + Guid.NewGuid().ToString("N"));
            try
            {
                string srcBundled = Path.Combine(GetProjectRoot(), "Assets/StellarFramework/Editor/StellarToolsHub/AISkills");
                string dstBundled = Path.Combine(tempProject, "Assets/StellarFramework/Editor/StellarToolsHub/AISkills");
                Directory.CreateDirectory(dstBundled);
                File.Copy(Path.Combine(srcBundled, "AGENTS.md"), Path.Combine(dstBundled, "AGENTS.md"));
                foreach (string skillName in RequiredSkillNames)
                {
                    string srcSkillDir = Path.Combine(srcBundled, skillName);
                    foreach (string srcFile in Directory.GetFiles(srcSkillDir, "*", SearchOption.AllDirectories))
                    {
                        if (srcFile.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                        string rel = srcFile.Substring(srcSkillDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string dstFile = Path.Combine(dstBundled, skillName, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dstFile));
                        File.Copy(srcFile, dstFile);
                    }
                }

                Assert.That(AiSkillsDeployer.IsDeployed(tempProject), Is.False);
                AiSkillsDeployer.DeployResult result = AiSkillsDeployer.DeployToProjectRoot(overwriteExisting: true, overrideProjectRoot: tempProject);
                Assert.That(result.Success, Is.True, result.Message);
                Assert.That(result.WrittenPaths.Count, Is.EqualTo(18));
                Assert.That(AiSkillsDeployer.IsDeployed(tempProject), Is.True);
                foreach (string relScript in RequiredSkillScripts)
                {
                    string deployedScript = Path.Combine(tempProject, ".agents", "skills", relScript.Replace('/', Path.DirectorySeparatorChar));
                    Assert.That(File.Exists(deployedScript), Is.True, $"Deployed script missing: {relScript}");
                }
            }
            finally
            {
                if (Directory.Exists(tempProject))
                {
                    Directory.Delete(tempProject, true);
                }
            }
        }

        [Test]
        public void AiSkillsDeployer_DeploysCleanlyWhenInstalledAsUpmPackageWithoutAssetsFolder()
        {
            string tempProject = Path.Combine(Path.GetTempPath(), "sf-upm-ai-deploy-" + Guid.NewGuid().ToString("N"));
            try
            {
                string srcBundled = Path.Combine(GetProjectRoot(), "Assets/StellarFramework/Editor/StellarToolsHub/AISkills");
                string dstBundled = Path.Combine(tempProject, "Packages/com.starrdream.stellarframework/Editor/StellarToolsHub/AISkills");
                Directory.CreateDirectory(dstBundled);
                File.Copy(Path.Combine(srcBundled, "AGENTS.md"), Path.Combine(dstBundled, "AGENTS.md"));
                foreach (string skillName in RequiredSkillNames)
                {
                    string srcSkillDir = Path.Combine(srcBundled, skillName);
                    foreach (string srcFile in Directory.GetFiles(srcSkillDir, "*", SearchOption.AllDirectories))
                    {
                        if (srcFile.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                        string rel = srcFile.Substring(srcSkillDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string dstFile = Path.Combine(dstBundled, skillName, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dstFile));
                        File.Copy(srcFile, dstFile);
                    }
                }

                AiSkillsDeployer.DeployResult result = AiSkillsDeployer.DeployToProjectRoot(overwriteExisting: true, overrideProjectRoot: tempProject);
                Assert.That(result.Success, Is.True, result.Message);
                Assert.That(result.WrittenPaths.Count, Is.EqualTo(18));
                Assert.That(AiSkillsDeployer.IsDeployed(tempProject), Is.True);
                Assert.That(AiSkillsDeployer.ReadSkillPreview("stellarframework-ui", tempProject), Does.Contain("StellarUIPanel"));
            }
            finally
            {
                if (Directory.Exists(tempProject))
                {
                    Directory.Delete(tempProject, true);
                }
            }
        }

        private static string GetProjectRoot()
        {
            return Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
        }
    }
}
