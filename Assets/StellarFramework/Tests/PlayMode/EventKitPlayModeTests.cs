using System.Collections;
using NUnit.Framework;
using StellarFramework.Event;
using UnityEngine;
using UnityEngine.TestTools;

namespace StellarFramework.Tests.PlayMode
{
    public struct PlayModeTestEventA : ITypeEvent
    {
    }

    public struct PlayModeTestEventB : ITypeEvent
    {
    }

    /// <summary>
    /// EventKit Token 池化 use-after-free 回归测试。
    /// 场景：Token 绑定生命周期触发器 → 手动注销（回池）→ 复用 → 旧宿主销毁。
    /// 修复前：旧宿主销毁会误注销复用后的新回调（幽灵 bug）。
    /// </summary>
    public class EventKitPlayModeTests
    {
        [UnityTest]
        public IEnumerator TokenPoolReuseDoesNotCancelNewCallback()
        {
            int callbackBCount = 0;

            GameObject host = new GameObject("EventHost");

            // 1. 注册回调 A 并绑定到 host 的生命周期。
            IUnRegister tokenA = GlobalTypeEvent.Register<PlayModeTestEventA>(_ => { });
            tokenA.UnRegisterWhenGameObjectDestroyed(host);

            // 2. 手动注销：tokenA 回收到 TokenPool，但 EventUnregisterTrigger 仍持有引用。
            tokenA.UnRegister();

            // 3. 复用池中的 token 注册回调 B。
            IUnRegister tokenB = GlobalTypeEvent.Register<PlayModeTestEventA>(_ => callbackBCount++);

            try
            {
                // 4. 销毁旧宿主：修复前会误注销回调 B。
                Object.Destroy(host);
                yield return null;

                // 5. 广播：回调 B 必须仍能收到事件。
                GlobalTypeEvent.Broadcast(new PlayModeTestEventA());

                Assert.AreEqual(1, callbackBCount,
                    "修复前：复用后的 Token 被旧宿主销毁时误注销，新回调收不到事件（use-after-free）。");
            }
            finally
            {
                tokenB.UnRegister();
            }
        }

        [UnityTest]
        public IEnumerator ManualUnRegisterThenReuseIsSafe()
        {
            int callbackBCount = 0;
            GameObject host = new GameObject("EventHost2");

            IUnRegister tokenA = GlobalTypeEvent.Register<PlayModeTestEventB>(_ => { });
            tokenA.UnRegisterWhenGameObjectDestroyed(host);
            tokenA.UnRegister();

            IUnRegister tokenB = GlobalTypeEvent.Register<PlayModeTestEventB>(_ => callbackBCount++);

            // 手动注销 tokenB，再销毁宿主：不应产生任何异常或误注销。
            tokenB.UnRegister();
            Object.Destroy(host);
            yield return null;

            GlobalTypeEvent.Broadcast(new PlayModeTestEventB());
            Assert.AreEqual(0, callbackBCount, "已注销的回调不应再被触发。");
        }

        [UnityTest]
        public IEnumerator DestroyingHostWithMultipleBindingsUnregistersAllWithoutMutationException()
        {
            int callbackCount = 0;
            GameObject host = new GameObject("EventHost_Destroy_Multiple");

            GlobalTypeEvent.Register<PlayModeTestEventA>(_ => callbackCount++)
                .UnRegisterWhenGameObjectDestroyed(host);
            GlobalTypeEvent.Register<PlayModeTestEventB>(_ => callbackCount++)
                .UnRegisterWhenGameObjectDestroyed(host);

            Object.Destroy(host);
            yield return null;

            GlobalTypeEvent.Broadcast(new PlayModeTestEventA());
            GlobalTypeEvent.Broadcast(new PlayModeTestEventB());

            Assert.AreEqual(0, callbackCount,
                "宿主销毁后，绑定到同一 EventUnregisterTrigger 的全部 Token 都必须安全注销。");
        }

        [UnityTest]
        public IEnumerator DisablingHostWithMultipleBindingsUnregistersAllWithoutMutationException()
        {
            int callbackCount = 0;
            GameObject host = new GameObject("EventHost_Disable_Multiple");
            EventUnregisterOnDisableTrigger lifecycle = host.AddComponent<EventUnregisterOnDisableTrigger>();

            GlobalTypeEvent.Register<PlayModeTestEventA>(_ => callbackCount++)
                .UnRegisterWhenDisabled(lifecycle);
            GlobalTypeEvent.Register<PlayModeTestEventB>(_ => callbackCount++)
                .UnRegisterWhenDisabled(lifecycle);

            host.SetActive(false);
            yield return null;

            GlobalTypeEvent.Broadcast(new PlayModeTestEventA());
            GlobalTypeEvent.Broadcast(new PlayModeTestEventB());

            Assert.AreEqual(0, callbackCount,
                "宿主失活后，绑定到同一 EventUnregisterOnDisableTrigger 的全部 Token 都必须安全注销。");

            Object.Destroy(host);
            yield return null;
        }
    }
}
