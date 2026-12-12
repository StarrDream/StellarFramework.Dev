using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using StellarFramework.Localization;
using StellarFramework.Localization.ResKit;
using StellarFramework.Localization.UnityUGUI;
using StellarFramework.Res;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class ConfigAndLocalizationResKitAdapterTests
    {
        private sealed class FakeResLoader : IResLoader
        {
            private readonly Func<string, Object> _resolver;
            public int ActiveLoadCount { get; private set; }
            public int RecycleCount { get; private set; }
            public readonly List<string> RequestedPaths = new List<string>();

            public FakeResLoader(Func<string, Object> resolver)
            {
                _resolver = resolver;
            }

            public T Load<T>(string path) where T : Object
            {
                RequestedPaths.Add(path);
                T asset = _resolver(path) as T;
                if (asset != null) ActiveLoadCount++;
                return asset;
            }

            public UniTask<T> LoadAsync<T>(string path, CancellationToken cancellationToken = default) where T : Object
            {
                cancellationToken.ThrowIfCancellationRequested();
                return UniTask.FromResult(Load<T>(path));
            }

            public UniTask PreloadAsync(IList<string> paths, Action<float> onProgress = null,
                CancellationToken cancellationToken = default)
            {
                return UniTask.CompletedTask;
            }

            public void Unload(string path)
            {
                if (ActiveLoadCount > 0) ActiveLoadCount--;
            }

            public void ReleaseAll()
            {
                ActiveLoadCount = 0;
            }

            public void RecycleToPool()
            {
                ActiveLoadCount = 0;
                RecycleCount++;
            }
        }

        [Serializable]
        private sealed class ItemConfigRow
        {
            public int Id;
            public string Name;
            public int Price;
        }

        [Test]
        public void ResKitConfigTextSource_LoadsStripsBomReleasesScopeAndHotReloads()
        {
            string loaderKey = "TestCfgRes_" + Guid.NewGuid().ToString("N");
            var createdLoaders = new List<FakeResLoader>();
            int version = 1;
            var v1Asset = new TextAsset("\ufeff[{\"Id\":1001,\"Name\":\"IronSword\",\"Price\":50}]");
            var v2Asset = new TextAsset("[{\"Id\":1001,\"Name\":\"IronSword\",\"Price\":99},{\"Id\":1002,\"Name\":\"Potion\",\"Price\":10}]");

            ResKit.RegisterLoader(loaderKey, _ =>
            {
                var loader = new FakeResLoader(path =>
                {
                    if (path == "Assets/GameRes/Configs/Tables/Items.json")
                    {
                        return version == 1 ? v1Asset : v2Asset;
                    }

                    return null;
                });
                createdLoaders.Add(loader);
                return loader;
            });

            try
            {
                var source = new ResKitConfigTextSource(
                    customLoaderKey: loaderKey,
                    pathResolver: rel => "Assets/GameRes/Configs/" + rel);

                var tableLoader = new JsonConfigTableLoader(source)
                    .RegisterTable<int, ItemConfigRow>("Items", "Tables/Items.json", row => row.Id);

                var registry = new ConfigTableRegistry();
                registry.ConfigureLoader(tableLoader);

                ConfigTable<int, ItemConfigRow> tableV1 = registry
                    .LoadAsync<ConfigTable<int, ItemConfigRow>>("Items")
                    .GetAwaiter().GetResult();

                Assert.That(tableV1, Is.Not.Null);
                Assert.That(tableV1.Count, Is.EqualTo(1));
                Assert.That(tableV1.GetRequired(1001).Price, Is.EqualTo(50));
                Assert.That(createdLoaders.Count, Is.EqualTo(1));
                Assert.That(createdLoaders[0].RecycleCount, Is.EqualTo(1), "Short-lived ResScope must dispose immediately after copying text.");

                // Simulate YooAsset hot-update replacing the TextAsset payload, then atomic reload.
                version = 2;
                int reloadedEvents = 0;
                registry.TableReloaded += (tableId, _) =>
                {
                    if (tableId == "Items") reloadedEvents++;
                };

                int reloadedCount = registry.ReloadAllAsync().GetAwaiter().GetResult();
                Assert.That(reloadedCount, Is.EqualTo(1));
                Assert.That(reloadedEvents, Is.EqualTo(1));

                ConfigTable<int, ItemConfigRow> tableV2 = registry.GetRequired<ConfigTable<int, ItemConfigRow>>("Items");
                Assert.That(tableV2.Count, Is.EqualTo(2));
                Assert.That(tableV2.GetRequired(1001).Price, Is.EqualTo(99));
                Assert.That(tableV2.GetRequired(1002).Name, Is.EqualTo("Potion"));
                Assert.That(createdLoaders.Count, Is.EqualTo(2));
                Assert.That(createdLoaders[1].RecycleCount, Is.EqualTo(1));
            }
            finally
            {
                ResKit.UnregisterLoader(loaderKey);
                Object.DestroyImmediate(v1Asset);
                Object.DestroyImmediate(v2Asset);
            }
        }

        [Test]
        public void ResKitConfigTextSource_PreferPersistentOverride_ReadsOverrideFileFirst()
        {
            string relPath = "TestOverrides/cfg_" + Guid.NewGuid().ToString("N") + ".json";
            string persistentPath = ConfigPathUtility.GetPersistentPath(relPath);
            string dir = Path.GetDirectoryName(persistentPath);
            Directory.CreateDirectory(dir);
            File.WriteAllText(persistentPath, "[{\"Id\":7,\"Name\":\"HotfixBanner\",\"Price\":1}]");

            try
            {
                var source = new ResKitConfigTextSource(
                    customLoaderKey: "NonExistentLoader",
                    preferPersistentOverride: true);

                ConfigTextLoadResult result = source.LoadAsync(relPath).GetAwaiter().GetResult();
                Assert.That(result.IsSuccess, Is.True, result.Error);
                Assert.That(result.IsUserSave, Is.True);
                Assert.That(result.Text, Does.Contain("HotfixBanner"));
            }
            finally
            {
                if (File.Exists(persistentPath))
                {
                    File.Delete(persistentPath);
                }
            }
        }

        [Test]
        public void LocalizedImageView_BindsSwitchesLocaleAndUsesFallbackPolicy()
        {
            var go = new GameObject("LocalizedImageViewTest");
            var context = go.AddComponent<LocalizationContext>();
            var image = go.AddComponent<Image>();
            var view = go.AddComponent<LocalizedImageView>();

            Texture2D texZh = new Texture2D(4, 4);
            Texture2D texEn = new Texture2D(4, 4);
            Sprite spriteZh = Sprite.Create(texZh, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);
            Sprite spriteEn = Sprite.Create(texEn, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);
            spriteZh.name = "Sprite_ZH";
            spriteEn.name = "Sprite_EN";

            LocalizationTableAsset textZh = ScriptableObject.CreateInstance<LocalizationTableAsset>();
            textZh.Configure("zh-CN", new[] { new LocalizationAuthoringEntry("ui.title", "标题") });
            LocalizationTableAsset textEn = ScriptableObject.CreateInstance<LocalizationTableAsset>();
            textEn.Configure("en-US", new[] { new LocalizationAuthoringEntry("ui.title", "Title") });
            LocalizationCatalogAsset textCatalog = ScriptableObject.CreateInstance<LocalizationCatalogAsset>();
            textCatalog.Configure(new[] { textZh, textEn }, "zh-CN", new[] { "en-US" });
            context.Configure(textCatalog);

            LocalizationSpriteTableAsset spTableZh = ScriptableObject.CreateInstance<LocalizationSpriteTableAsset>();
            spTableZh.Configure("zh-CN", new[]
            {
                new LocalizationSpriteAuthoringEntry("banner.main", spriteZh)
            });
            LocalizationSpriteTableAsset spTableEn = ScriptableObject.CreateInstance<LocalizationSpriteTableAsset>();
            spTableEn.Configure("en-US", new[]
            {
                new LocalizationSpriteAuthoringEntry("banner.main", spriteEn),
                new LocalizationSpriteAuthoringEntry("banner.fallbackOnly", spriteEn)
            });
            LocalizationSpriteCatalogAsset spCatalog = ScriptableObject.CreateInstance<LocalizationSpriteCatalogAsset>();
            spCatalog.Configure(new[] { spTableZh, spTableEn });

            try
            {
                view.Configure(context, spCatalog, image, "banner.main");
                Assert.That(view.Bind(out string bindError), Is.True, bindError);
                Assert.That(image.sprite, Is.SameAs(spriteZh));

                Assert.That(context.SetLocale("en-US", out string locErr), Is.True, locErr);
                Assert.That(image.sprite, Is.SameAs(spriteEn));

                // Switch back to zh-CN and request a key that only exists in en-US fallback
                Assert.That(context.SetLocale("zh-CN", out locErr), Is.True, locErr);
                Assert.That(view.SetKey("banner.fallbackOnly", out string keyErr), Is.True, keyErr);
                Assert.That(image.sprite, Is.SameAs(spriteEn));
            }
            finally
            {
                view.Unbind();
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(spCatalog);
                Object.DestroyImmediate(spTableZh);
                Object.DestroyImmediate(spTableEn);
                Object.DestroyImmediate(textCatalog);
                Object.DestroyImmediate(textZh);
                Object.DestroyImmediate(textEn);
                Object.DestroyImmediate(spriteZh);
                Object.DestroyImmediate(spriteEn);
                Object.DestroyImmediate(texZh);
                Object.DestroyImmediate(texEn);
            }
        }

        [Test]
        public void ResKitLocalizedImageView_LoadsViaResKitSwapsAtomicallyAndReleasesOldScope()
        {
            string loaderKey = "TestLocImg_" + Guid.NewGuid().ToString("N");
            var createdLoaders = new List<FakeResLoader>();

            Texture2D texZh = new Texture2D(4, 4);
            Texture2D texEn = new Texture2D(4, 4);
            Sprite spriteZh = Sprite.Create(texZh, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);
            Sprite spriteEn = Sprite.Create(texEn, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);

            ResKit.RegisterLoader(loaderKey, _ =>
            {
                var loader = new FakeResLoader(path =>
                {
                    if (path == "Assets/Art/Localized/zh-CN/logo") return spriteZh;
                    if (path == "Assets/Art/Localized/en-US/logo") return spriteEn;
                    if (path == "Assets/Art/Localized/en-US/only_en") return spriteEn;
                    return null;
                });
                createdLoaders.Add(loader);
                return loader;
            });

            var go = new GameObject("ResKitLocalizedImageViewTest");
            var context = go.AddComponent<LocalizationContext>();
            var image = go.AddComponent<Image>();
            var view = go.AddComponent<ResKitLocalizedImageView>();

            LocalizationTableAsset textZh = ScriptableObject.CreateInstance<LocalizationTableAsset>();
            textZh.Configure("zh-CN", new[]
            {
                new LocalizationAuthoringEntry("img.logo", "Assets/Art/Localized/zh-CN/logo")
            });
            LocalizationTableAsset textEn = ScriptableObject.CreateInstance<LocalizationTableAsset>();
            textEn.Configure("en-US", new[]
            {
                new LocalizationAuthoringEntry("img.logo", "Assets/Art/Localized/en-US/logo")
            });
            LocalizationCatalogAsset textCatalog = ScriptableObject.CreateInstance<LocalizationCatalogAsset>();
            textCatalog.Configure(new[] { textZh, textEn }, "zh-CN", new[] { "en-US" });
            context.Configure(textCatalog);

            try
            {
                // Mode 1: Text-table path lookup
                view.Configure(context, image, "img.logo", resolvePathFromTextTable: true, customLoaderKey: loaderKey);
                bool bound = view.BindAndRefreshAsync().GetAwaiter().GetResult();
                Assert.That(bound, Is.True);
                Assert.That(image.sprite, Is.SameAs(spriteZh));
                Assert.That(view.CurrentAssetPath, Is.EqualTo("Assets/Art/Localized/zh-CN/logo"));
                Assert.That(createdLoaders.Count, Is.EqualTo(1));
                Assert.That(createdLoaders[0].RecycleCount, Is.EqualTo(0));

                // Switch locale -> loads en-US and recycles previous zh-CN ResScope!
                Assert.That(context.SetLocale("en-US", out string locErr), Is.True, locErr);
                Assert.That(image.sprite, Is.SameAs(spriteEn));
                Assert.That(view.CurrentAssetPath, Is.EqualTo("Assets/Art/Localized/en-US/logo"));
                Assert.That(createdLoaders[0].RecycleCount, Is.EqualTo(1), "Previous locale ResScope must be released after swap.");

                // Mode 2: Template mode with fallback (zh-CN missing -> falls back to en-US)
                Assert.That(context.SetLocale("zh-CN", out locErr), Is.True, locErr);
                view.Configure(
                    context,
                    image,
                    "only_en",
                    resolvePathFromTextTable: false,
                    assetPathTemplate: "Assets/Art/Localized/{locale}/{key}",
                    customLoaderKey: loaderKey);
                bool loadedFallback = view.RefreshAsync().GetAwaiter().GetResult();
                Assert.That(loadedFallback, Is.True);
                Assert.That(image.sprite, Is.SameAs(spriteEn));
                Assert.That(view.CurrentAssetPath, Is.EqualTo("Assets/Art/Localized/en-US/only_en"));

                // Unbind releases active scope cleanly
                view.Unbind(releaseLoadedSprite: true);
                Assert.That(image.sprite, Is.Null);
                Assert.That(createdLoaders[createdLoaders.Count - 1].RecycleCount, Is.EqualTo(1));
            }
            finally
            {
                view.Unbind(releaseLoadedSprite: true);
                ResKit.UnregisterLoader(loaderKey);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(textCatalog);
                Object.DestroyImmediate(textZh);
                Object.DestroyImmediate(textEn);
                Object.DestroyImmediate(spriteZh);
                Object.DestroyImmediate(spriteEn);
                Object.DestroyImmediate(texZh);
                Object.DestroyImmediate(texEn);
            }
        }
    }
}
