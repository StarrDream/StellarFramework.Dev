using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using StellarFramework.Settings;
using UnityEngine;
using UnityEngine.TestTools;

namespace StellarFramework.Tests.PlayMode
{
    public sealed class StellarBootstrapPlayModeTests
    {
        private sealed class TrackingDisposable : IDisposable
        {
            public int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }

        private sealed class RecordingBootstrap : StellarBootstrapBase
        {
            public readonly List<string> Events = new List<string>();
            public readonly TrackingDisposable ArchitectureDisposable = new TrackingDisposable();
            public bool ThrowInResources;
            public string FailedStage;

            protected override void OnConfigureLogging() => Events.Add("1:Logging");
            protected override void OnConfigureServices() => Events.Add("2:Services");

            protected override IEnumerator OnInitializeResources()
            {
                Events.Add("3:ResourcesStart");
                yield return null;
                if (ThrowInResources)
                {
                    throw new InvalidOperationException("Simulated resource boot error");
                }

                Events.Add("3:ResourcesEnd");
            }

            protected override IDisposable OnCreateAndInitArchitecture()
            {
                Events.Add("4:Architecture");
                return ArchitectureDisposable;
            }

            protected override IEnumerator OnGameReady()
            {
                Events.Add("5:ReadyStart");
                yield return null;
                Events.Add("5:ReadyEnd");
            }

            protected override void OnBootstrapFailed(string stageName, Exception exception)
            {
                FailedStage = stageName;
                Events.Add("Failed:" + stageName);
            }

            protected override void OnShutdown()
            {
                Events.Add("Shutdown");
            }
        }

        [UnityTest]
        public IEnumerator RunsFiveStagesInOrderAndDisposesArchitectureIdempotently()
        {
            var host = new GameObject("StellarBootstrapSuccessTest");
            host.SetActive(false);
            var bootstrap = host.AddComponent<RecordingBootstrap>();
            host.SetActive(true);

            // Wait for Start + 2 coroutine frames
            yield return null;
            yield return null;
            yield return null;
            yield return null;

            Assert.That(bootstrap.State, Is.EqualTo(StellarBootstrapState.Running));
            CollectionAssert.AreEqual(
                new[] { "1:Logging", "2:Services", "3:ResourcesStart", "3:ResourcesEnd", "4:Architecture", "5:ReadyStart", "5:ReadyEnd" },
                bootstrap.Events);

            bootstrap.Shutdown();
            bootstrap.Shutdown();

            Assert.That(bootstrap.State, Is.EqualTo(StellarBootstrapState.ShutDown));
            Assert.That(bootstrap.ArchitectureDisposable.DisposeCount, Is.EqualTo(1));
            Assert.That(bootstrap.Events[bootstrap.Events.Count - 1], Is.EqualTo("Shutdown"));

            UnityEngine.Object.Destroy(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CapturesStageFailureAndStopsSubsequentStages()
        {
            var host = new GameObject("StellarBootstrapFailureTest");
            host.SetActive(false);
            var bootstrap = host.AddComponent<RecordingBootstrap>();
            bootstrap.ThrowInResources = true;
            host.SetActive(true);

            yield return null;
            yield return null;
            yield return null;

            Assert.That(bootstrap.State, Is.EqualTo(StellarBootstrapState.Failed));
            Assert.That(bootstrap.FailedStage, Is.EqualTo("OnInitializeResources"));
            Assert.That(bootstrap.LastError, Is.Not.Null);
            CollectionAssert.AreEqual(
                new[] { "1:Logging", "2:Services", "3:ResourcesStart", "Failed:OnInitializeResources" },
                bootstrap.Events);

            UnityEngine.Object.Destroy(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SettingsKitQuickStart_IsIdempotentAndInitializesPages()
        {
            SettingsKit.QuickStart();
            SettingsKit.QuickStart();

            Assert.That(SettingsKit.IsInitialized, Is.True);
            Assert.That(SettingsKit.GetPages().Count, Is.GreaterThan(0));
            yield return null;
        }
    }
}
