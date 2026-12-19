#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace StellarFramework.Editor.Modules
{
    [StellarTool("SettingsKit 设置中心", "框架核心", 6)]
    public class SettingsKitHubModule : ToolModule
    {
        private const string RuntimeFolderPath =
            "Assets/StellarFramework/Runtime/Kits/SettingsKit";
        private const string GuidePath =
            "Assets/StellarFramework/FrameworkDoc/02-Kits/SettingsKit/SettingsKit-设置系统-说明文档-Guide.md";

        public override string Icon => "d_SettingsIcon";
        public override string Description => L(
            "统一打开 SettingsKit 文档并定位 Runtime 源码；Kit 用法由 FrameworkDoc 维护。",
            "Open SettingsKit documentation and locate Runtime source code; Kit usage is maintained in FrameworkDoc.");

        public override void OnGUI()
        {
            Section(L("总览", "Overview"));
            EditorGUILayout.HelpBox(
                L("SettingsKit 负责设置定义、存储、应用策略、回滚以及页面级扩展，核心层保持与具体 UI 解耦。",
                    "SettingsKit handles setting definitions, storage, apply strategies, rollback, and page-level extensions while keeping the core decoupled from concrete UI."),
                MessageType.Info);

            Section(L("快捷入口", "Quick Actions"));
            if (PrimaryButton(L("打开指南", "Open Guide"), GUILayout.Height(32)))
            {
                OpenAsset(GuidePath);
            }

            EditorGUILayout.HelpBox(
                L("SettingsKit 不再维护独立 Sample 场景。最小接入、Provider 扩展、存储和 ApplyStrategy 用法统一以 FrameworkDoc 为准。",
                    "SettingsKit no longer maintains a standalone Sample scene. Refer to FrameworkDoc for minimal setup, Provider extensions, storage, and ApplyStrategy usage."),
                MessageType.None);

            Section(L("目录", "Directory"));
            if (GUILayout.Button(L("定位 SettingsKit 目录", "Locate SettingsKit Folder"), GUILayout.Height(28)))
            {
                string absolutePath = StellarFrameworkPathUtility.ResolveAbsolutePath(RuntimeFolderPath);
                EditorUtility.RevealInFinder(absolutePath);
            }
        }

        private static void OpenAsset(string assetPath)
        {
            string resolvedPath = StellarFrameworkPathUtility.ResolveAssetPath(assetPath);
            UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(resolvedPath);
            if (asset == null)
            {
                Debug.LogError($"[SettingsKitHubModule] 未找到资源: {resolvedPath}");
                return;
            }

            AssetDatabase.OpenAsset(asset);
            EditorGUIUtility.PingObject(asset);
        }

    }
}
#endif
