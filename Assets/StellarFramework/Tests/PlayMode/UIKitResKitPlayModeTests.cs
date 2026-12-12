using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using StellarFramework.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace StellarFramework.Tests.PlayMode
{
    /// <summary>
    /// UIKit 2.0 PlayMode 回归与商业能力验证：UIRoot 初始化、多实例弹窗、模态遮罩点击关闭、SortingOrder 分段及异步过渡动画防点穿锁。
    /// </summary>
    public class UIKitResKitPlayModeTests
    {
        private readonly List<GameObject> _tempPrefabs = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            if (UIKit.Instance != null)
            {
                UIKit.DestroyAllPanels();
                UnityEngine.Object.DestroyImmediate(UIKit.Instance.gameObject);
            }

            for (int i = 0; i < _tempPrefabs.Count; i++)
            {
                if (_tempPrefabs[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_tempPrefabs[i]);
                }
            }

            _tempPrefabs.Clear();
        }

        [UnityTest]
        public IEnumerator UIKit_Init_Succeeds()
        {
            yield return UIKit.Instance.InitAsync().ToCoroutine();

            UIKitRuntimeSnapshot snapshot = UIKit.TakeSnapshot();
            Assert.IsTrue(snapshot.IsInitialized, snapshot.ToMultilineString());
        }

        [UnityTest]
        public IEnumerator MultiInstanceModalSortingOrderAndAsyncTransitionWorkEndToEnd()
        {
            GameObject rootPrefab = CreateInMemoryUIRootPrefab();
            GameObject modalPrefab = CreatePanelPrefab<ModalMultiTestPanel>();
            var strategy = new FakeUiLoadStrategy(rootPrefab, new Dictionary<string, GameObject>
            {
                [nameof(ModalMultiTestPanel)] = modalPrefab
            });

            UIKit.Instance.Configure(strategy);
            yield return UIKit.Instance.InitAsync().ToCoroutine();

            // 1. 打开两个同类型多实例弹窗，校验各自独立、独立 SortingOrder 分段与模态遮罩
            ModalMultiTestPanel first = null;
            ModalMultiTestPanel second = null;
            yield return UniTask.ToCoroutine(async () =>
            {
                first = await UIKit.OpenInstanceAsync<ModalMultiTestPanel>();
                second = await UIKit.OpenInstanceAsync<ModalMultiTestPanel>();
            });

            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(first, Is.Not.SameAs(second));
            Assert.That(first.OpenAnimRan, Is.True);
            Assert.That(second.OpenAnimRan, Is.True);
            Assert.That(second.AssignedSortingOrder - first.AssignedSortingOrder, Is.EqualTo(100));
            Assert.That(UIKit.GetInstances<ModalMultiTestPanel>().Count, Is.EqualTo(2));
            Assert.That(UIKit.IsInputBlocked, Is.False);

            // 2. 点击模态遮罩自动关闭第一个弹窗；此时还有第二个存活，不应提前卸载 Prefab
            Transform popupLayer = first.transform.parent;
            Button backdropButton = null;
            for (int i = 0; i < popupLayer.childCount; i++)
            {
                Transform child = popupLayer.GetChild(i);
                if (child.name.StartsWith("[ModalBackdrop_", StringComparison.Ordinal))
                {
                    backdropButton = child.GetComponent<Button>();
                    break;
                }
            }

            Assert.That(backdropButton, Is.Not.Null, "Expected modal backdrop button behind ModalMultiTestPanel.");
            backdropButton.onClick.Invoke();
            yield return null;

            Assert.That(UIKit.GetInstances<ModalMultiTestPanel>().Count, Is.EqualTo(1));
            Assert.That(strategy.UnloadedPanels, Does.Not.Contain(nameof(ModalMultiTestPanel)));

            // 3. 异步关闭最后一个实例：触发关闭动画并最终卸载 Prefab
            yield return UIKit.CloseInstanceAsync(second).ToCoroutine();
            yield return null;

            Assert.That(second.CloseAnimRan, Is.True);
            Assert.That(UIKit.GetInstances<ModalMultiTestPanel>().Count, Is.EqualTo(0));
            Assert.That(strategy.UnloadedPanels, Does.Contain(nameof(ModalMultiTestPanel)));
            Assert.That(UIKit.IsInputBlocked, Is.False);
        }

        private GameObject CreateInMemoryUIRootPrefab()
        {
            var root = new GameObject("TestUIRootPrefab", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.SetActive(false);
            foreach (string roleName in new[] { "DynamicCanvas", "StaticCanvas" })
            {
                var roleGo = new GameObject(roleName, typeof(RectTransform), typeof(Canvas));
                roleGo.transform.SetParent(root.transform, false);
                var fullRoot = new GameObject("FullScreenRoot", typeof(RectTransform));
                fullRoot.transform.SetParent(roleGo.transform, false);
                foreach (UIPanelBase.PanelLayer layer in Enum.GetValues(typeof(UIPanelBase.PanelLayer)))
                {
                    var layerGo = new GameObject(layer.ToString(), typeof(RectTransform));
                    layerGo.transform.SetParent(fullRoot.transform, false);
                }
            }

            _tempPrefabs.Add(root);
            return root;
        }

        private GameObject CreatePanelPrefab<TPanel>() where TPanel : UIPanelBase
        {
            var go = new GameObject(typeof(TPanel).Name, typeof(RectTransform), typeof(CanvasGroup), typeof(TPanel));
            go.SetActive(false);
            _tempPrefabs.Add(go);
            return go;
        }

        private sealed class ModalMultiTestPanel : UIPanelBase
        {
            public bool OpenAnimRan { get; private set; }
            public bool CloseAnimRan { get; private set; }

            public override void OnInit()
            {
                layer = PanelLayer.Popup;
                useModalBackdrop = true;
                closeOnBackdropClick = true;
                overrideSortingOrder = true;
                sortingOrderStep = 100;
            }

            public override async UniTask PlayOpenAnimationAsync(CancellationToken cancellationToken)
            {
                Assert.That(UIKit.IsInputBlocked, Is.True, "Transition input shield must be active during open animation.");
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                OpenAnimRan = true;
            }

            public override async UniTask PlayCloseAnimationAsync(CancellationToken cancellationToken)
            {
                Assert.That(UIKit.IsInputBlocked, Is.True, "Transition input shield must be active during close animation.");
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                CloseAnimRan = true;
            }
        }

        private sealed class FakeUiLoadStrategy : IUILoadStrategy
        {
            private readonly GameObject _root;
            private readonly Dictionary<string, GameObject> _panels;
            public readonly List<string> UnloadedPanels = new List<string>();

            public FakeUiLoadStrategy(GameObject root, Dictionary<string, GameObject> panels)
            {
                _root = root;
                _panels = panels;
            }

            public bool SupportSyncLoad => true;
            public GameObject LoadUIRoot() => _root;
            public UniTask<GameObject> LoadUIRootAsync(CancellationToken cancellationToken) => UniTask.FromResult(_root);
            public GameObject LoadPanelPrefab(string panelName) => _panels.TryGetValue(panelName, out GameObject go) ? go : null;
            public UniTask<GameObject> LoadPanelPrefabAsync(string panelName, CancellationToken cancellationToken) => UniTask.FromResult(LoadPanelPrefab(panelName));
            public void UnloadPanelPrefab(string panelName) => UnloadedPanels.Add(panelName);
            public void ReleaseAll() { }
        }
    }
}
