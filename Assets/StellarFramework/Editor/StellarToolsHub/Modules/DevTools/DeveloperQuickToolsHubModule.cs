#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StellarFramework.Editor.DevTools
{
    [StellarTool("开发者快捷工具", "生产力", -100)]
    public sealed class DeveloperQuickToolsHubModule : ToolModule
    {
        private string _newGroupName = "";
        private string _selectedGroupName = DeveloperQuickToolsStore.DefaultFavoriteGroupName;
        private Vector2 _sceneScroll;
        private Vector2 _favoriteScroll;
        private string _sceneSearch = "";
        private float _customTimeScale = 1f;

        public override string Icon => "d_SceneViewTools";
        public override string Description => L(
            "管理个人场景收藏、最近打开、调试倍速和常用本机开发入口。",
            "Manage personal scene favorites, recent scenes, debug time scale, and common local developer shortcuts.");

        public override void OnEnable()
        {
            DeveloperQuickToolsStore.Reload();
            EnsureSelectedGroup();
            _customTimeScale = DeveloperQuickToolsStore.Preferences.SelectedTimeScale;
        }

        public override void OnGUI()
        {
            DeveloperQuickToolsSceneService.CleanupMissingSceneReferences(false);

            DrawStatus();
            DrawSceneActions();
            DrawTimeScale();
            DrawFavoriteGroups();
            DrawRecentScenes();
            DrawProjectScenes();
            DrawLocalUtilities();
        }

        private void DrawStatus()
        {
            Section(L("当前状态", "Current Status"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(L("当前场景", "Active Scene"), DeveloperQuickToolsSceneService.CurrentSceneName);
                EditorGUILayout.LabelField(L("场景路径", "Scene Path"), string.IsNullOrEmpty(DeveloperQuickToolsSceneService.CurrentScenePath)
                    ? L("当前场景尚未保存", "Active scene is unsaved")
                    : DeveloperQuickToolsSceneService.CurrentScenePath);
                EditorGUILayout.LabelField(L("当前倍速", "Current Time Scale"), DeveloperQuickToolsTime.CurrentLabel);
                DeveloperQuickToolsStore.Preferences.CompactToolbar =
                    EditorGUILayout.ToggleLeft(L("SceneView 工具条使用紧凑模式", "Use compact mode for SceneView toolbar"), DeveloperQuickToolsStore.Preferences.CompactToolbar);

                using (new GUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("保存个人工具配置", "Save Personal Settings"), GUILayout.Height(24)))
                    {
                        DeveloperQuickToolsStore.Save();
                        SceneView.RepaintAll();
                        Window.ShowNotification(new GUIContent(L("个人工具配置已保存", "Personal tool settings saved")));
                    }
#if UNITY_2021_2_OR_NEWER
                    if (GUILayout.Button(L("在 Scene 视图显示悬浮栏", "Show SceneView Overlay"), GUILayout.Height(24)))
                    {
                        DeveloperQuickToolsOverlay.SetOverlayVisible(true);
                        Window.ShowNotification(new GUIContent(L("已呼出 SceneView「星河开发工具」悬浮栏", "Shown SceneView 'Stellar Dev Tools' overlay")));
                    }
#endif
                }
            }
        }

        private void DrawSceneActions()
        {
            Section(L("场景快捷操作", "Scene Quick Actions"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new GUILayout.HorizontalScope())
                {
                    string favoriteLabel = DeveloperQuickToolsSceneService.IsCurrentSceneFavorite()
                        ? L("取消收藏当前场景", "Unfavorite Active Scene")
                        : L("收藏当前场景", "Favorite Active Scene");
                    if (PrimaryButton(favoriteLabel, GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.ToggleCurrentSceneFavorite();
                    }

                    if (GUILayout.Button(L("重新打开当前场景", "Reload Active Scene"), GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.ReloadActiveScene();
                    }

                    if (GUILayout.Button(L("定位当前场景资源", "Ping Active Scene Asset"), GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.PingCurrentScene();
                    }
                }

                using (new GUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("打开当前场景目录", "Reveal Active Scene Folder"), GUILayout.Height(26)))
                    {
                        DeveloperQuickToolsSceneService.RevealCurrentSceneFolder();
                    }

                    EditorGUILayout.HelpBox(
                        L("快捷切换只显示业务工程场景，不显示 StellarFramework 框架自带样例场景。",
                            "Quick switch only lists project scenes and excludes built-in StellarFramework sample scenes."),
                        MessageType.Info);
                }
            }
        }

        private void DrawTimeScale()
        {
            Section(L("倍速调试", "Time Scale Debugging"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.HelpBox(
                    L("倍速会同步设置 Time.timeScale 与 Time.fixedDeltaTime。退出 PlayMode 时自动恢复 1x 和原始 fixedDeltaTime。",
                        "Time scale updates both Time.timeScale and Time.fixedDeltaTime, and automatically resets to 1x and the original fixedDeltaTime when exiting Play Mode."),
                    MessageType.Info);

                using (new GUILayout.HorizontalScope())
                {
                    foreach (float preset in DeveloperQuickToolsLogic.CompactTimeScalePresets)
                    {
                        if (GUILayout.Button(DeveloperQuickToolsTime.FormatTimeScale(preset), GUILayout.Height(26)))
                        {
                            DeveloperQuickToolsTime.SetTimeScale(preset, true);
                            _customTimeScale = preset;
                        }
                    }
                }

                using (new GUILayout.HorizontalScope())
                {
                    _customTimeScale = EditorGUILayout.Slider(L("自定义倍速", "Custom Time Scale"), _customTimeScale, 0f, 100f);
                    if (GUILayout.Button(L("应用", "Apply"), GUILayout.Width(80)))
                    {
                        DeveloperQuickToolsTime.SetTimeScale(_customTimeScale, true);
                    }

                    if (GUILayout.Button(L("恢复 1x", "Reset 1x"), GUILayout.Width(80)))
                    {
                        DeveloperQuickToolsTime.SetTimeScale(1f, true);
                        _customTimeScale = 1f;
                    }
                }

                EditorGUILayout.LabelField(L("预设", "Presets"), string.Join(" / ",
                    DeveloperQuickToolsStore.Preferences.TimeScalePresets.Select(DeveloperQuickToolsTime.FormatTimeScale)));
            }
        }

        private void DrawFavoriteGroups()
        {
            Section(L("个人场景收藏", "Personal Scene Favorites"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EnsureSelectedGroup();
                string[] groupNames = DeveloperQuickToolsStore.Preferences.FavoriteGroups
                    .Select(group => group.Name)
                    .ToArray();

                int selectedIndex = Mathf.Max(0, Array.IndexOf(groupNames, _selectedGroupName));
                selectedIndex = EditorGUILayout.Popup(L("当前分组", "Active Group"), selectedIndex, groupNames);
                if (groupNames.Length > 0) _selectedGroupName = groupNames[selectedIndex];

                using (new GUILayout.HorizontalScope())
                {
                    _newGroupName = EditorGUILayout.TextField(L("新分组", "New Group"), _newGroupName);
                    if (GUILayout.Button(L("新增分组", "Add Group"), GUILayout.Width(100)))
                    {
                        if (string.IsNullOrWhiteSpace(_newGroupName))
                        {
                            Window.ShowNotification(new GUIContent(L("分组名称不能为空", "Group name cannot be empty")));
                        }
                        else
                        {
                            DeveloperQuickToolsStore.GetOrCreateGroup(_newGroupName);
                            _selectedGroupName = _newGroupName.Trim();
                            _newGroupName = "";
                        }
                    }

                    if (GUILayout.Button(L("删除分组", "Delete Group"), GUILayout.Width(100)))
                    {
                        if (EditorUtility.DisplayDialog(
                            L("删除收藏分组", "Delete Favorite Group"),
                            L("确定删除分组“{0}”吗？", "Delete group \"{0}\"?", _selectedGroupName),
                            L("删除", "Delete"),
                            L("取消", "Cancel")))
                        {
                            DeveloperQuickToolsStore.RemoveGroup(_selectedGroupName);
                            EnsureSelectedGroup();
                        }
                    }
                }

                _favoriteScroll = EditorGUILayout.BeginScrollView(_favoriteScroll, GUILayout.MinHeight(80), GUILayout.MaxHeight(180));
                List<DeveloperQuickSceneReference> favoriteScenes = DeveloperQuickToolsStore.Preferences.FavoriteGroups
                    .Where(group => group?.Scenes != null)
                    .SelectMany(group => group.Scenes)
                    .Where(scene => scene != null)
                    .GroupBy(scene => string.IsNullOrEmpty(scene.Guid) ? scene.Path : scene.Guid)
                    .Select(group => group.First())
                    .ToList();

                if (favoriteScenes.Count == 0)
                {
                    EditorGUILayout.HelpBox(
                        L("当前分组还没有收藏场景。可以从当前场景或下方工程场景列表加入。",
                            "No favorite scenes in this group yet. Add the active scene or choose from Project Scenes below."),
                        MessageType.Info);
                }
                else
                {
                    foreach (DeveloperQuickSceneReference scene in favoriteScenes)
                    {
                        DrawSceneReferenceRow(scene,
                            () => DeveloperQuickToolsSceneService.OpenScene(scene),
                            () => DeveloperQuickToolsSceneService.PingScene(DeveloperQuickToolsSceneService.ResolvePath(scene)),
                            () => DeveloperQuickToolsSceneService.RemoveFavoriteScene(scene),
                            L("取消收藏", "Unfavorite"));
                    }
                }

                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawRecentScenes()
        {
            Section(L("最近打开", "Recent Scenes"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                DeveloperQuickToolsStore.Preferences.RecentLimit =
                    EditorGUILayout.IntSlider(L("记录数量", "History Limit"), DeveloperQuickToolsStore.Preferences.RecentLimit, 3, 50);

                using (new GUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("保存数量设置", "Save Limit"), GUILayout.Height(24)))
                    {
                        DeveloperQuickToolsStore.Save();
                    }

                    if (GUILayout.Button(L("清空最近打开", "Clear Recent"), GUILayout.Height(24)))
                    {
                        DeveloperQuickToolsStore.Preferences.RecentScenes.Clear();
                        DeveloperQuickToolsStore.Save();
                    }
                }

                foreach (DeveloperQuickSceneReference scene in DeveloperQuickToolsStore.Preferences.RecentScenes.ToList())
                {
                    DrawSceneReferenceRow(scene,
                        () => DeveloperQuickToolsSceneService.OpenScene(scene),
                        () => DeveloperQuickToolsSceneService.PingScene(DeveloperQuickToolsSceneService.ResolvePath(scene)),
                        () =>
                        {
                            DeveloperQuickToolsStore.Preferences.RecentScenes.Remove(scene);
                            DeveloperQuickToolsStore.Save();
                        },
                        L("移除", "Remove"));
                }
            }
        }

        private void DrawProjectScenes()
        {
            Section(L("工程场景列表", "Project Scenes"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                _sceneSearch = EditorGUILayout.TextField(L("搜索场景", "Search Scenes"), _sceneSearch);
                List<DeveloperQuickSceneReference> scenes = DeveloperQuickToolsSceneService.GetAllProjectScenes();
                List<DeveloperQuickSceneReference> frameworkScenes = DeveloperQuickToolsSceneService.GetFrameworkScenes();
                if (!string.IsNullOrWhiteSpace(_sceneSearch))
                {
                    scenes = scenes.Where(scene =>
                            scene.DisplayName.IndexOf(_sceneSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            scene.Path.IndexOf(_sceneSearch, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToList();
                    frameworkScenes = frameworkScenes.Where(scene =>
                            scene.DisplayName.IndexOf(_sceneSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            scene.Path.IndexOf(_sceneSearch, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToList();
                }

                _sceneScroll = EditorGUILayout.BeginScrollView(_sceneScroll, GUILayout.MinHeight(120), GUILayout.MaxHeight(260));
                DrawSceneRows(scenes);

                if (frameworkScenes.Count > 0)
                {
                    GUILayout.Space(6);
                    EditorGUILayout.LabelField(L("StellarFramework 框架场景", "StellarFramework Scenes"), EditorStyles.miniBoldLabel);
                    DrawSceneRows(frameworkScenes);
                }

                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawLocalUtilities()
        {
            Section(L("本机调试工具", "Local Debug Utilities"));
            using (new GUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new GUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(L("打开 persistentDataPath", "Open persistentDataPath"), GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.OpenPersistentDataPath();
                    }

                    if (GUILayout.Button(L("打开当前场景目录", "Reveal Active Scene Folder"), GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.RevealCurrentSceneFolder();
                    }

                    if (DangerButton(L("清理 PlayerPrefs", "Clear PlayerPrefs"), GUILayout.Height(28)))
                    {
                        DeveloperQuickToolsSceneService.ClearPlayerPrefsWithConfirm();
                    }
                }

                if (GUILayout.Button(L("重置开发者快捷工具个人配置", "Reset Developer Quick Tools Settings"), GUILayout.Height(28)))
                {
                    if (EditorUtility.DisplayDialog(
                        L("重置个人配置", "Reset Personal Settings"),
                        L("确定重置场景收藏、最近打开和倍速预设吗？", "Reset scene favorites, recent scenes, and time scale presets?"),
                        L("重置", "Reset"),
                        L("取消", "Cancel")))
                    {
                        DeveloperQuickToolsStore.Reset();
                        EnsureSelectedGroup();
                    }
                }
            }
        }

        private static void DrawSceneReferenceRow(
            DeveloperQuickSceneReference scene,
            Action open,
            Action ping,
            Action removeOrFavorite,
            string removeLabel = "移除")
        {
            string path = DeveloperQuickToolsSceneService.ResolvePath(scene);
            bool valid = !string.IsNullOrEmpty(path);
            string effectiveRemoveLabel = removeLabel == "移除" ? L("移除", "Remove") : removeLabel;

            using (new GUILayout.HorizontalScope())
            {
                GUI.enabled = valid;
                if (GUILayout.Button(scene.DisplayName, EditorStyles.miniButtonLeft, GUILayout.Width(180)))
                {
                    open?.Invoke();
                }

                GUILayout.Label(valid ? path : L("{0}（已失效）", "{0} (Missing)", scene.Path), EditorStyles.miniLabel);

                if (GUILayout.Button(L("定位", "Ping"), EditorStyles.miniButtonMid, GUILayout.Width(48)))
                {
                    ping?.Invoke();
                }

                GUI.enabled = true;
                if (GUILayout.Button(effectiveRemoveLabel, EditorStyles.miniButtonRight, GUILayout.Width(72)))
                {
                    removeOrFavorite?.Invoke();
                }
            }
        }

        private void DrawSceneRows(List<DeveloperQuickSceneReference> scenes)
        {
            foreach (DeveloperQuickSceneReference scene in scenes)
            {
                bool isFavorite = DeveloperQuickToolsLogic.IsFavorite(DeveloperQuickToolsStore.Preferences, scene);
                DrawSceneReferenceRow(scene,
                    () => DeveloperQuickToolsSceneService.OpenScene(scene),
                    () => DeveloperQuickToolsSceneService.PingScene(DeveloperQuickToolsSceneService.ResolvePath(scene)),
                    () =>
                    {
                        if (isFavorite)
                        {
                            DeveloperQuickToolsSceneService.RemoveFavoriteScene(scene);
                        }
                        else
                        {
                            DeveloperQuickToolsSceneService.AddFavoriteScene(_selectedGroupName, DeveloperQuickToolsSceneService.ResolvePath(scene));
                        }
                    },
                    isFavorite ? L("取消收藏", "Unfavorite") : L("收藏", "Favorite"));
            }
        }

        private void EnsureSelectedGroup()
        {
            DeveloperQuickToolsStore.Preferences.EnsureDefaults();
            if (DeveloperQuickToolsStore.Preferences.FavoriteGroups.All(group => group.Name != _selectedGroupName))
            {
                _selectedGroupName = DeveloperQuickToolsStore.Preferences.FavoriteGroups[0].Name;
            }
        }
    }
}
#endif
