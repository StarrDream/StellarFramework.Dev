using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using StellarFramework.Audio;
using StellarFramework.Pool;
using UnityEngine;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class M3CoreKitsCommercialTests
    {
        [Test]
        public void PoolKitPrewarmClearCapacityAndGameObjectPoolWork()
        {
            PoolKit.Clear<PooledItem>();
            PoolKit.SetMaxCount<PooledItem>(4);
            PoolKit.Prewarm<PooledItem>(10);
            Assert.That(PoolKit.GetCachedCount<PooledItem>(), Is.EqualTo(4));

            PooledItem item = PoolKit.Allocate<PooledItem>();
            Assert.That(item.AllocatedCount, Is.EqualTo(1));
            Assert.That(PoolKit.GetCachedCount<PooledItem>(), Is.EqualTo(3));
            PoolKit.Recycle(item);
            Assert.That(item.RecycledCount, Is.EqualTo(2));
            PoolKit.SetMaxCount<PooledItem>(2);
            Assert.That(PoolKit.GetCachedCount<PooledItem>(), Is.EqualTo(2));
            PoolKit.Clear<PooledItem>();
            Assert.That(PoolKit.GetCachedCount<PooledItem>(), Is.EqualTo(0));
            PoolKit.SetMaxCount<PooledItem>(500);

            // GameObjectPool + PoolKit.Spawn / Despawn
            var prefab = new GameObject("BulletPrefab", typeof(PooledMarkerBehaviour));
            prefab.SetActive(false);
            try
            {
                PoolKit.ClearAllPrefabPools();
                GameObjectPool pool = PoolKit.PrewarmPrefab(prefab, 3, maxCount: 4);
                Assert.That(pool.CachedCount, Is.EqualTo(3));

                GameObject spawned = PoolKit.Spawn(prefab, new Vector3(3f, 4f, 5f), Quaternion.identity);
                Assert.That(spawned, Is.Not.Null);
                Assert.That(spawned.activeSelf, Is.True);
                Assert.That(spawned.transform.position, Is.EqualTo(new Vector3(3f, 4f, 5f)));
                var marker = spawned.GetComponent<PooledMarkerBehaviour>();
                Assert.That(marker.AllocateCount, Is.EqualTo(1));

                Assert.That(PoolKit.Despawn(spawned), Is.True);
                Assert.That(spawned.activeSelf, Is.False);
                Assert.That(marker.RecycleCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(pool.CachedCount, Is.EqualTo(3));
            }
            finally
            {
                PoolKit.ClearAllPrefabPools();
                UnityEngine.Object.DestroyImmediate(prefab);
            }
        }

        [Test]
        public void LogKitChannelFilteringAndRollingFileSinkRotateCleanly()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "StellarLogTest_" + Guid.NewGuid().ToString("N"));
            LogLevel prevMin = LogKit.MinimumLevel;
            try
            {
                LogKit.ClearChannelLevels();
                LogKit.MinimumLevel = LogLevel.Warning;
                LogKit.SetChannelLevel("Combat", LogLevel.Info);

                Assert.That(LogKit.IsEnabled("UI", LogLevel.Info), Is.False);
                Assert.That(LogKit.IsEnabled("UI", LogLevel.Warning), Is.True);
                Assert.That(LogKit.IsEnabled("Combat", LogLevel.Info), Is.True);

                RollingFileLogSink sink = LogKit.EnableFileLogging(
                    directory: tempDir,
                    baseFileName: "test.log",
                    maxFileBytes: 1024,
                    maxRetainedFiles: 3,
                    autoFlushAll: true);

                string filler = new string('X', 200);
                for (int i = 0; i < 20; i++)
                {
                    LogKit.LogChannel(LogLevel.Info, "Combat", $"Hit #{i} {filler}");
                }

                string[] files = sink.GetLogFiles();
                Assert.That(files.Length, Is.InRange(2, 3), "Expected rolling rotation within maxRetainedFiles=3.");
                string latest = sink.ReadLogFile();
                Assert.That(latest, Does.Contain("[INFO] [Combat] Hit #19"));
            }
            finally
            {
                LogKit.DisableFileLogging();
                LogKit.ClearChannelLevels();
                LogKit.MinimumLevel = prevMin;
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void ConfigTableRejectsDuplicateKeysAndJsonLoaderSupportsAtomicHotReload()
        {
            Assert.Throws<InvalidOperationException>(() =>
            {
                _ = new ConfigTable<int, ItemRow>("Items", new[]
                {
                    new ItemRow { Id = 1, Name = "Sword" },
                    new ItemRow { Id = 1, Name = "Duplicate" }
                }, r => r.Id);
            });

            var textSource = new MutableMemoryConfigTextSource
            {
                Json = "[{\"Id\":1,\"Name\":\"Potion\",\"Price\":10},{\"Id\":2,\"Name\":\"Elixir\",\"Price\":50}]"
            };
            var loader = new JsonConfigTableLoader(textSource)
                .RegisterTable<int, ItemRow>("ItemTable", "Tables/Items.json", r => r.Id);

            var registry = new ConfigTableRegistry();
            registry.ConfigureLoader(loader);

            string reloadedId = null;
            registry.TableReloaded += (id, _) => reloadedId = id;

            ConfigTable<int, ItemRow> tableV1 = registry.LoadAsync<ConfigTable<int, ItemRow>>("ItemTable").GetAwaiter().GetResult();
            Assert.That(tableV1.Count, Is.EqualTo(2));
            Assert.That(tableV1.GetRequired(1).Name, Is.EqualTo("Potion"));

            // Hot-reload v2
            textSource.Json = "[{\"Id\":1,\"Name\":\"SuperPotion\",\"Price\":25}]";
            int reloadedCount = registry.ReloadAllAsync().GetAwaiter().GetResult();
            Assert.That(reloadedCount, Is.EqualTo(1));
            Assert.That(reloadedId, Is.EqualTo("ItemTable"));
            Assert.That(registry.GetRequired<ConfigTable<int, ItemRow>>("ItemTable").GetRequired(1).Name, Is.EqualTo("SuperPotion"));

            // Failed reload must preserve existing v2 table atomically
            textSource.ShouldFail = true;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("JsonConfigTableLoader"));
            ConfigTable<int, ItemRow> failed = registry.ReloadAsync<ConfigTable<int, ItemRow>>("ItemTable").GetAwaiter().GetResult();
            Assert.That(failed, Is.Null);
            Assert.That(registry.GetRequired<ConfigTable<int, ItemRow>>("ItemTable").GetRequired(1).Name, Is.EqualTo("SuperPotion"));
        }

        [Test]
        public void AudioPlayOptionsDefaultsAndHandleInvalidSemanticsArePredictable()
        {
            AudioPlayOptions defaults = AudioPlayOptions.Default;
            Assert.That(defaults.Volume, Is.EqualTo(1f));
            Assert.That(defaults.Pitch, Is.EqualTo(1f));
            Assert.That(defaults.Loop, Is.False);
            Assert.That(defaults.Channel, Is.EqualTo(AudioChannel.Sfx));
            Assert.That(defaults.MaxDistance, Is.GreaterThan(defaults.MinDistance));

            Assert.That(AudioHandle.Invalid.IsValid, Is.False);
            Assert.That(AudioHandle.Invalid.IsActive, Is.False);
            Assert.DoesNotThrow(() => AudioHandle.Invalid.Stop());
            Assert.DoesNotThrow(() => AudioHandle.Invalid.Pause());
            Assert.DoesNotThrow(() => AudioHandle.Invalid.Resume());
        }

        private sealed class PooledItem : IPoolable
        {
            public int AllocatedCount;
            public int RecycledCount;
            public void OnAllocated() => AllocatedCount++;
            public void OnRecycled() => RecycledCount++;
        }

        private sealed class PooledMarkerBehaviour : MonoBehaviour, IPoolable
        {
            public int AllocateCount;
            public int RecycleCount;
            public void OnAllocated() => AllocateCount++;
            public void OnRecycled() => RecycleCount++;
        }

        private sealed class ItemRow
        {
            public int Id;
            public string Name;
            public int Price;
        }

        private sealed class MutableMemoryConfigTextSource : IConfigTextSource
        {
            public string Json;
            public bool ShouldFail;

            public UniTask<ConfigTextLoadResult> LoadAsync(string relativePath, CancellationToken cancellationToken = default)
            {
                return ShouldFail
                    ? UniTask.FromResult(new ConfigTextLoadResult(null, false, "Simulated read failure"))
                    : UniTask.FromResult(new ConfigTextLoadResult(Json, false));
            }
        }
    }
}
