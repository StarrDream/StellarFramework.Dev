using System;
using System.Collections.Generic;
using NUnit.Framework;
using StellarFramework.UI;
using UnityEngine;

namespace StellarFramework.Tests.UIKit
{
    public sealed class UIKitCommercialFeaturesTests
    {
        [Test]
        public void PanelRootFallsBackToSelfWhenNoRootChildExists()
        {
            var go = new GameObject("NoRootChildPanel", typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                var panel = go.AddComponent<SimpleTestPanel>();
                Assert.That(panel.Root, Is.SameAs(go),
                    "UIPanelBase.Root should fall back to its own GameObject instead of failing when no 'root' child exists.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SubViewLifecycleFollowsHostPanelCloseAndDestroy()
        {
            var hostGo = new GameObject("HostPanel", typeof(RectTransform), typeof(CanvasGroup));
            var subGo = new GameObject("SubTab", typeof(RectTransform));
            subGo.transform.SetParent(hostGo.transform, false);

            var panel = hostGo.AddComponent<SimpleTestPanel>();
            var subView = subGo.AddComponent<TestSubView>();

            panel.ShowSubView(subView);
            Assert.That(subView.InitCount, Is.EqualTo(1));
            Assert.That(subView.ShowCount, Is.EqualTo(1));
            Assert.That(subView.IsShown, Is.True);

            panel.OnClose();
            Assert.That(subView.HideCount, Is.EqualTo(1));
            Assert.That(subView.IsShown, Is.False);
            Assert.That(subGo.activeSelf, Is.False);

            panel.DisposeSubViews();
            Assert.That(subView.DisposeCount, Is.EqualTo(1));
            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void StellarUIPanelBindsReadOnlyModelOnOpenAndRunsCleanupOnClose()
        {
            var arch = new TestUiArchitecture();
            arch.Init();

            var go = new GameObject("MsvPanel", typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                var panel = go.AddComponent<TestStellarMsvPanel>();
                panel.TargetArchitecture = arch;

                panel.OnOpen(null);
                Assert.That(panel.BindCount, Is.EqualTo(1));
                Assert.That(panel.ObservedValue, Is.EqualTo(42));
                Assert.That(panel.CleanupCount, Is.EqualTo(0));

                panel.OnClose();
                Assert.That(panel.UnbindCount, Is.EqualTo(1));
                Assert.That(panel.CleanupCount, Is.EqualTo(2));

                // Closing again must not double-unbind.
                panel.OnClose();
                Assert.That(panel.UnbindCount, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                arch.Dispose();
            }
        }

        [Test]
        public void LayerBaseSortingOrderMaintainsNonOverlappingIntervals()
        {
            int bottom = StellarFramework.UI.UIKit.GetLayerBaseSortingOrder(UIPanelBase.PanelLayer.Bottom);
            int middle = StellarFramework.UI.UIKit.GetLayerBaseSortingOrder(UIPanelBase.PanelLayer.Middle);
            int top = StellarFramework.UI.UIKit.GetLayerBaseSortingOrder(UIPanelBase.PanelLayer.Top);
            int popup = StellarFramework.UI.UIKit.GetLayerBaseSortingOrder(UIPanelBase.PanelLayer.Popup);
            int system = StellarFramework.UI.UIKit.GetLayerBaseSortingOrder(UIPanelBase.PanelLayer.System);

            Assert.That(middle - bottom, Is.GreaterThanOrEqualTo(1000));
            Assert.That(top - middle, Is.GreaterThanOrEqualTo(1000));
            Assert.That(popup - top, Is.GreaterThanOrEqualTo(1000));
            Assert.That(system - popup, Is.GreaterThanOrEqualTo(1000));
        }

        private sealed class SimpleTestPanel : UIPanelBase
        {
        }

        private sealed class TestSubView : UISubViewBase
        {
            public int InitCount;
            public int ShowCount;
            public int HideCount;
            public int DisposeCount;

            protected override void OnInit() => InitCount++;
            protected override void OnShow(UIPanelDataBase data) => ShowCount++;
            protected override void OnHide() => HideCount++;
            protected override void OnDispose() => DisposeCount++;
        }

        private interface IReadOnlyTestUiModel : IReadOnlyModel
        {
            int Score { get; }
        }

        private sealed class TestUiModel : AbstractModel, IReadOnlyTestUiModel
        {
            public int Score { get; set; } = 42;
        }

        private sealed class TestUiArchitecture : Architecture<TestUiArchitecture>
        {
            protected override void InitModules()
            {
                RegisterModel(new TestUiModel());
            }
        }

        private sealed class TestStellarMsvPanel : StellarUIPanel
        {
            public IReadOnlyArchitecture TargetArchitecture;
            public int BindCount;
            public int UnbindCount;
            public int CleanupCount;
            public int ObservedValue;

            public override IReadOnlyArchitecture Architecture => TargetArchitecture;

            public override void OnBind()
            {
                BindCount++;
                ObservedValue = this.GetReadOnlyModel<IReadOnlyTestUiModel>()?.Score ?? -1;
                RegisterCleanup(() => CleanupCount++);
                RegisterCleanup(new ActionDisposable(() => CleanupCount++));
            }

            public override void OnUnbind()
            {
                UnbindCount++;
            }

            private sealed class ActionDisposable : IDisposable
            {
                private readonly Action _onDispose;
                public ActionDisposable(Action onDispose) => _onDispose = onDispose;
                public void Dispose() => _onDispose?.Invoke();
            }
        }
    }
}
