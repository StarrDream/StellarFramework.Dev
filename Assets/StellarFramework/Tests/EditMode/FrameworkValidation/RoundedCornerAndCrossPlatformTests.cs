using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StellarFramework.UI.Adaptation;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class RoundedCornerAndCrossPlatformTests
    {
        [Test]
        public void UIRoundedCornerInsets_ApplyToSafeArea_ShrinksConservativelyAndNeverExpands()
        {
            var corners = new UIRoundedCornerInsets(100f, 100f, 100f, 100f);
            Rect full = new Rect(0f, 0f, 2400f, 1080f);

            Rect result = UIRoundedCornerInsets.ApplyToSafeArea(2400, 1080, full, corners, 0.30f);
            Assert.That(result.xMin, Is.EqualTo(30f).Within(0.01f));
            Assert.That(result.yMin, Is.EqualTo(30f).Within(0.01f));
            Assert.That(result.xMax, Is.EqualTo(2370f).Within(0.01f));
            Assert.That(result.yMax, Is.EqualTo(1050f).Within(0.01f));

            // When SafeArea already has larger left/bottom inset (e.g. notch + home bar), never expand outside SafeArea!
            Rect notched = Rect.MinMaxRect(120f, 60f, 2380f, 1080f);
            Rect union = UIRoundedCornerInsets.ApplyToSafeArea(2400, 1080, notched, corners, 0.30f);
            Assert.That(union.xMin, Is.EqualTo(120f).Within(0.01f));
            Assert.That(union.yMin, Is.EqualTo(60f).Within(0.01f));
            Assert.That(union.xMax, Is.EqualTo(2370f).Within(0.01f));
            Assert.That(union.yMax, Is.EqualTo(1050f).Within(0.01f));

            // Corner exclusion rects produce 4 screen-space corner squares
            var rects = new List<Rect>();
            corners.AppendCornerExclusionRects(2400, 1080, rects, 0.30f);
            Assert.That(rects.Count, Is.EqualTo(4));
        }

        [Test]
        public void UIAdaptationController_AppliesRoundedCornersAndFallbackOnlyOnTallDisplays()
        {
            var canvasGo = new GameObject("RoundedCanvas", typeof(Canvas), typeof(CanvasScaler));
            var safeRootGo = new GameObject("SafeAreaRoot", typeof(RectTransform));
            safeRootGo.transform.SetParent(canvasGo.transform, false);
            var safeRoot = safeRootGo.GetComponent<RectTransform>();
            var controller = canvasGo.AddComponent<UIAdaptationController>();
            var profile = ScriptableObject.CreateInstance<UIAdaptationProfile>();

            try
            {
                profile.Configure(new Vector2(1920f, 1080f), 0.5f, applySafeArea: true, breakpoints: null);
                profile.ConfigureRoundedCorners(
                    applyRoundedCornerSafeInset: true,
                    cornerSafeInsetFactor: 0.30f,
                    fallbackCornerRadiusRatio: 0.05f,
                    fallbackCornerMinShapeAspect: 2.0f);
                controller.Configure(profile, safeRoot);

                // 1) Flat 16:9 PC display (aspect 1.778 < 2.0): fallback does NOT trigger
                controller.Apply(1920, 1080, new Rect(0, 0, 1920, 1080));
                Assert.That(controller.CurrentGeometry.HasRoundedCorners, Is.False);
                Assert.That(safeRoot.anchorMin.x, Is.EqualTo(0f).Within(0.0001f));
                Assert.That(safeRoot.anchorMax.x, Is.EqualTo(1f).Within(0.0001f));

                // 2) Tall 20:9 phone without OS corner data (aspect 2.22 >= 2.0): fallback triggers (1080 * 0.05 = 54px -> 16.2px inset)
                controller.Apply(2400, 1080, new Rect(0, 0, 2400, 1080));
                Assert.That(controller.CurrentGeometry.HasRoundedCorners, Is.True);
                Assert.That(controller.CurrentGeometry.RoundedCorners.TopLeft, Is.EqualTo(54f).Within(0.1f));
                Assert.That(safeRoot.anchorMin.x, Is.GreaterThan(0.005f));
                Assert.That(safeRoot.anchorMax.x, Is.LessThan(0.995f));

                // 3) Explicit OS-reported rounded corners override fallback
                controller.Apply(2400, 1080, new Rect(0, 0, 2400, 1080), Array.Empty<Rect>(),
                    new UIRoundedCornerInsets(120f, 120f, 120f, 120f));
                Assert.That(controller.CurrentGeometry.RoundedCorners.TopLeft, Is.EqualTo(120f).Within(0.1f));
                Assert.That(controller.CurrentGeometry.SafeArea.xMin, Is.EqualTo(36f).Within(0.1f));
                Assert.That(controller.CurrentGeometry.SafeArea.yMax, Is.EqualTo(1044f).Within(0.1f));
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void UIRoundedCornerPadding_AdjustsOffsetsAndRestoresBaseline()
        {
            var canvasGo = new GameObject("PaddingCanvas", typeof(Canvas), typeof(CanvasScaler));
            var hudGo = new GameObject("CornerHud", typeof(RectTransform));
            hudGo.transform.SetParent(canvasGo.transform, false);
            var hudRect = hudGo.GetComponent<RectTransform>();
            hudRect.anchorMin = Vector2.zero;
            hudRect.anchorMax = Vector2.one;
            hudRect.offsetMin = new Vector2(10f, 10f);
            hudRect.offsetMax = new Vector2(-10f, -10f);

            var controller = canvasGo.AddComponent<UIAdaptationController>();
            var padding = hudGo.AddComponent<UIRoundedCornerPadding>();
            var profile = ScriptableObject.CreateInstance<UIAdaptationProfile>();

            try
            {
                profile.Configure(new Vector2(1920f, 1080f), 0.5f, applySafeArea: true, breakpoints: null);
                controller.Configure(profile, null);
                padding.Configure(controller, insetFactor: 0.30f);

                controller.Apply(2400, 1080, new Rect(0, 0, 2400, 1080), Array.Empty<Rect>(),
                    UIRoundedCornerInsets.Uniform(100f));
                padding.ApplyGeometry(controller.CurrentGeometry);

                Assert.That(hudRect.offsetMin.x, Is.GreaterThan(10f));
                Assert.That(hudRect.offsetMax.x, Is.LessThan(-10f));

                // Flat screen restores baseline exactly
                controller.Apply(1920, 1080, new Rect(0, 0, 1920, 1080), Array.Empty<Rect>(),
                    UIRoundedCornerInsets.None);
                padding.ApplyGeometry(controller.CurrentGeometry);
                Assert.That(hudRect.offsetMin, Is.EqualTo(new Vector2(10f, 10f)));
                Assert.That(hudRect.offsetMax, Is.EqualTo(new Vector2(-10f, -10f)));
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
                Object.DestroyImmediate(profile);
            }
        }

        [Serializable]
        private sealed class WebGlSavePayload
        {
            public int Gold;
            public string Chapter;
        }

        [Test]
        public void PlayerPrefsSaveStorage_SupportsFullSaveLoadBackupAndDeleteRoundTrip()
        {
            string prefix = "SF_TestPrefs_" + Guid.NewGuid().ToString("N") + "_";
            string slot = "slot_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var storage = new PlayerPrefsSaveStorage(prefix);

            try
            {
                SaveKit.Initialize(b => b.UseStorage(storage).SetApplicationVersion("2.0.0"));
                int gold = 250;
                string chapter = "Ch2";
                SaveKit.RegisterSimple(
                    "progress",
                    () => new WebGlSavePayload { Gold = gold, Chapter = chapter },
                    loaded =>
                    {
                        gold = loaded.Gold;
                        chapter = loaded.Chapter;
                    });

                SaveResult save1 = SaveKit.SaveAsync(slot).GetAwaiter().GetResult();
                Assert.That(save1.IsSuccess, Is.True, save1.ErrorMessage);

                gold = 500;
                chapter = "Ch3";
                SaveResult save2 = SaveKit.SaveAsync(slot).GetAwaiter().GetResult();
                Assert.That(save2.IsSuccess, Is.True, save2.ErrorMessage);

                gold = 0;
                chapter = string.Empty;
                SaveResult load = SaveKit.LoadAsync(slot).GetAwaiter().GetResult();
                Assert.That(load.IsSuccess, Is.True, load.ErrorMessage);
                Assert.That(gold, Is.EqualTo(500));
                Assert.That(chapter, Is.EqualTo("Ch3"));

                IReadOnlyList<SaveSlotInfo> slots = storage.ListSlotsAsync(new SaveKitOptions(), default).GetAwaiter().GetResult();
                Assert.That(slots.Count, Is.EqualTo(1));
                Assert.That(slots[0].HasBackup, Is.True);
                Assert.That(slots[0].IsHealthy, Is.True);

                SaveResult del = SaveKit.DeleteAsync(slot).GetAwaiter().GetResult();
                Assert.That(del.IsSuccess, Is.True, del.ErrorMessage);
                Assert.That(storage.ListSlotsAsync(new SaveKitOptions(), default).GetAwaiter().GetResult().Count, Is.EqualTo(0));
            }
            finally
            {
                SaveKit.Initialize();
                PlayerPrefs.DeleteKey(prefix + "__slot_index__");
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void AllRuntimeAssemblies_HaveNoSinglePlatformLocks()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string runtimeRoot = Path.Combine(projectRoot, "Assets/StellarFramework/Runtime");
            string[] asmdefs = Directory.GetFiles(runtimeRoot, "*.asmdef", SearchOption.AllDirectories);
            Assert.That(asmdefs.Length, Is.GreaterThan(10));

            foreach (string asmdefPath in asmdefs)
            {
                string fileName = Path.GetFileName(asmdefPath);
                if (fileName.EndsWith(".Editor.asmdef", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string json = File.ReadAllText(asmdefPath);
                Assert.That(json, Does.Not.Contain("\"StandaloneWindows"),
                    $"Runtime asmdef must not hardcode Windows platform lock: {asmdefPath}");
                Assert.That(json, Does.Not.Contain("\"Android\""),
                    $"Runtime asmdef must not hardcode Android platform lock: {asmdefPath}");
                Assert.That(json, Does.Not.Contain("\"iOS\""),
                    $"Runtime asmdef must not hardcode iOS platform lock: {asmdefPath}");
            }
        }

        [Test]
        public void OptionalThirdPartyAdapters_MustUseDefineConstraintsForZeroErrorUpmInstall()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string[] mustBeGated =
            {
                "Assets/StellarFramework/Runtime/Kits/Reskit/Loaders/YooAssetLoader/StellarFramework.ResKit.YooAsset.asmdef",
                "Assets/StellarFramework/Runtime/Kits/Reskit/ContentUpdate/YooAsset/StellarFramework.ResKit.ContentUpdate.YooAsset.asmdef",
                "Assets/StellarFramework/Editor/StellarToolsHub/Modules/YooAssetBuild/StellarFramework.ToolsHub.YooAssetBuild.Editor.asmdef",
                "Assets/StellarFramework/Editor/StellarToolsHub/Modules/HotUpdatePublisher/Build/YooAsset/StellarFramework.ToolsHub.HotUpdatePublisher.YooAsset.Editor.asmdef",
                "Assets/StellarFramework/Editor/StellarToolsHub/Modules/HotUpdatePublisher/Build/HybridCLR/StellarFramework.ToolsHub.HotUpdatePublisher.HybridCLR.Editor.asmdef",
                "Assets/StellarFramework/Runtime/Kits/Reskit/Loaders/AddressableLoader/StellarFramework.ResKit.Addressables.asmdef",
                "Assets/StellarFramework/Runtime/Kits/LocalizationKit/Adapters/TMP/StellarFramework.LocalizationKit.TMPAdapter.asmdef"
            };

            foreach (string relPath in mustBeGated)
            {
                string fullPath = Path.Combine(projectRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert.That(File.Exists(fullPath), Is.True, $"Missing asmdef: {relPath}");
                string json = File.ReadAllText(fullPath);
                Assert.That(json, Does.Contain("\"defineConstraints\""), $"Missing defineConstraints: {relPath}");
                Assert.That(json, Does.Contain("\"versionDefines\""), $"Missing versionDefines: {relPath}");
                Assert.That(json, Does.Not.Contain("\"defineConstraints\": []"), $"Empty defineConstraints breaks UPM install: {relPath}");
            }
        }
    }
}
