using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using StellarFramework.Audio;
using UnityEngine;
using UnityEngine.TestTools;

namespace StellarFramework.Tests.PlayMode
{
    public sealed class AudioKitPlayModeTests
    {
        private AudioClip _testClip;

        [SetUp]
        public void SetUp()
        {
            _testClip = AudioClip.Create("TestBeep", 44100, 1, 44100, false);
            AudioKit.PersistSettingsToPlayerPrefs = false;
            AudioKit.DefaultSameClipCooldownSeconds = 0f;
            AudioKit.DefaultMaxConcurrentSameClip = 0;
        }

        [TearDown]
        public void TearDown()
        {
            AudioKit.StopAllSounds();
            AudioKit.StopMusic();
            AudioKit.PersistSettingsToPlayerPrefs = true;
            AudioKit.DefaultSameClipCooldownSeconds = 0f;
            AudioKit.DefaultMaxConcurrentSameClip = 0;
            if (AudioManager.HasInstance)
            {
                Object.DestroyImmediate(AudioManager.Instance.gameObject);
            }

            if (_testClip != null)
            {
                Object.DestroyImmediate(_testClip);
            }
        }

        [UnityTest]
        public IEnumerator MixerlessInitHandleControlCooldownConcurrencyAndPauseAllWork()
        {
            var loader = new InMemoryAudioLoader(_testClip);
            AudioKit.Init(loader);
            AudioKit.SoundOn = true;
            AudioKit.SoundVolume = 0.8f;
            Assert.That(AudioKit.SoundVolume, Is.EqualTo(0.8f).Within(0.001f));

            // 1. Loop sound controlled via AudioHandle
            AudioPlayOptions loopOpt = AudioPlayOptions.Default;
            loopOpt.Loop = true;
            loopOpt.CooldownSeconds = 0.5f;
            loopOpt.MaxConcurrentSameClip = 2;

            AudioHandle h1 = AudioKit.PlaySound("sfx/laser", loopOpt);
            Assert.That(h1.IsValid, Is.True);
            Assert.That(h1.IsActive, Is.True);

            // Immediate repeat within cooldown is rejected
            AudioHandle rejectedByCooldown = AudioKit.PlaySound("sfx/laser", loopOpt);
            Assert.That(rejectedByCooldown.IsValid, Is.False);

            // Bypass cooldown with distinct options to test concurrency cap=2
            AudioPlayOptions capOpt = AudioPlayOptions.Default;
            capOpt.Loop = true;
            capOpt.MaxConcurrentSameClip = 2;
            AudioHandle h2 = AudioKit.PlaySound("sfx/laser", capOpt);
            AudioHandle rejectedByCap = AudioKit.PlaySound("sfx/laser", capOpt);
            Assert.That(h2.IsValid, Is.True);
            Assert.That(rejectedByCap.IsValid, Is.False);

            yield return null;
            Assert.That(h1.IsActive, Is.True);
            Assert.That(h2.IsActive, Is.True);

            // PauseAll / ResumeAll / Handle Stop
            AudioKit.PauseAll();
            yield return null;
            Assert.That(h1.IsActive, Is.True, "Paused sounds must not be prematurely recycled.");
            AudioKit.ResumeAll();
            yield return null;

            h1.Stop();
            Assert.That(h1.IsActive, Is.False);
            Assert.That(h2.IsActive, Is.True);

            AudioKit.StopAllSounds();
            Assert.That(h2.IsActive, Is.False);
        }

        private sealed class InMemoryAudioLoader : IAudioLoader
        {
            private readonly AudioClip _clip;
            public InMemoryAudioLoader(AudioClip clip) => _clip = clip;
            public UniTask<AudioClip> LoadAudioAsync(string path, CancellationToken cancellationToken = default) =>
                UniTask.FromResult(_clip);
            public void Release() { }
        }
    }
}
