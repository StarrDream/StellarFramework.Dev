using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace StellarFramework.Tests.PlayMode
{
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public sealed class HttpKitScopeTests
    {
        private HttpListener _server;
        private string _url;

        [SetUp]
        public void StartServer()
        {
            var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            _url = $"http://127.0.0.1:{port}/scope/";
            _server = new HttpListener();
            _server.Prefixes.Add(_url);
            _server.Start();
            HttpKit.SetRequestScope(string.Empty);
            HttpKit.ClearAuthToken();
            HttpKit.ClearBaseUrl();
            HttpKit.ClearDefaultHeaders();
            HttpKit.ClearInterceptors();
            HttpKit.SetDefaultRetryPolicy(HttpRetryPolicy.None);
        }

        [TearDown]
        public void StopServer()
        {
            _server?.Close();
            HttpImageDownload.ClearCache();
            HttpKit.Instance.CancelAllRequests();
            UnityEngine.Object.DestroyImmediate(HttpKit.Instance.gameObject);
        }

        [UnityTest]
        public IEnumerator ChangedTokenDoesNotBlockAnotherAccountAndSameTokenIsDeduplicated()
        {
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            var config = new RequestConfig { preventDuplicate = true };
            HttpKit.SetAuthToken("account-A");
            Task<HttpResponse> a = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            HttpKit.SetAuthToken("account-B");
            Task<HttpResponse> b = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            Task<HttpResponse> duplicate = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => duplicate.IsCompleted);
            Assert.That(duplicate.Result.error, Does.Contain("Duplicate"));
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext first = accept.Result;
            accept = _server.GetContextAsync();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext second = accept.Result;
            Assert.That(new[] { first.Request.Headers["Authorization"], second.Request.Headers["Authorization"] },
                Is.EquivalentTo(new[] { "Bearer account-A", "Bearer account-B" }));
            Reply(first, first.Request.Headers["Authorization"]);
            Reply(second, second.Request.Headers["Authorization"]);
            yield return WaitFor(() => a.IsCompleted && b.IsCompleted);
            Assert.That(a.Result.isSuccess, Is.True, a.Result.error);
            Assert.That(b.Result.isSuccess, Is.True, b.Result.error);
            Assert.That(a.Result.responseText, Is.EqualTo("Bearer account-A"));
            Assert.That(b.Result.responseText, Is.EqualTo("Bearer account-B"));
        }

        [UnityTest]
        public IEnumerator CookieAccountsUseExplicitScopesAndSwitchCancelsThePreviousSession()
        {
            HttpKit.SetRequestScope("account:A");
            var config = new RequestConfig { autoInjectToken = false, preventDuplicate = true };
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            Task<HttpResponse> a = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext old = accept.Result;
            HttpKit.SetRequestScope("account:B");
            accept = _server.GetContextAsync();
            Task<HttpResponse> b = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => a.IsCompleted && accept.IsCompleted);
            Assert.That(a.Result.isSuccess, Is.False);
            Assert.That(a.Result.error, Is.EqualTo("Request Cancelled"));
            Reply(accept.Result, "account-B");
            old.Response.Close();
            yield return WaitFor(() => b.IsCompleted);
            Assert.That(b.Result.isSuccess, Is.True, b.Result.error);
            Assert.That(b.Result.responseText, Is.EqualTo("account-B"));
        }

        [UnityTest]
        public IEnumerator AtomicAuthContextSwitchCancelsTheOldAccountAndSendsOnlyTheNewToken()
        {
            var config = new RequestConfig { preventDuplicate = true };
            HttpKit.SetAuthContext("account:A", "token-A");
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            Task<HttpResponse> a = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext old = accept.Result;
            Assert.That(old.Request.Headers["Authorization"], Is.EqualTo("Bearer token-A"));
            HttpKit.SetAuthContext("account:B", "token-B");
            accept = _server.GetContextAsync();
            Task<HttpResponse> b = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => a.IsCompleted && accept.IsCompleted);
            Assert.That(a.Result.error, Is.EqualTo("Request Cancelled"));
            Assert.That(accept.Result.Request.Headers["Authorization"], Is.EqualTo("Bearer token-B"));
            Reply(accept.Result, "account-B");
            old.Response.Close();
            yield return WaitFor(() => b.IsCompleted);
            Assert.That(b.Result.isSuccess, Is.True, b.Result.error);
        }

        [UnityTest]
        public IEnumerator HeaderCaseOrderAndCallerMutationDoNotChangeTheRequestIdentity()
        {
            HttpKit.SetAuthToken("global-token");
            var config = new RequestConfig
            {
                preventDuplicate = true,
                requestScope = "account:A",
                headers = new Dictionary<string, string>
                {
                    ["authorization"] = "Bearer explicit-token",
                    ["Accept-Language"] = "zh-CN"
                }
            };
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            Task<HttpResponse> a = HttpKit.SendAsync("get", _url, config: config).AsTask();
            var equivalent = new RequestConfig
            {
                preventDuplicate = true,
                requestScope = "account:A",
                headers = new Dictionary<string, string>
                {
                    ["accept-language"] = "zh-CN",
                    ["Authorization"] = "Bearer explicit-token"
                }
            };
            Task<HttpResponse> duplicate = HttpKit.SendAsync("GET", _url, config: equivalent).AsTask();
            yield return WaitFor(() => duplicate.IsCompleted);
            Assert.That(duplicate.Result.error, Does.Contain("Duplicate"));
            config.headers["authorization"] = "Bearer changed-token";
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext context = accept.Result;
            Assert.That(context.Request.Headers["Authorization"], Is.EqualTo("Bearer explicit-token"));
            Assert.That(context.Request.Headers["Accept-Language"], Is.EqualTo("zh-CN"));
            HttpKit.Instance.CancelRequest(_url, config: equivalent);
            yield return WaitFor(() => a.IsCompleted);
            Assert.That(a.Result.error, Is.EqualTo("Request Cancelled"));
            context.Response.Close();
        }

        [UnityTest]
        public IEnumerator ImageDownloadsAndCacheAreIsolatedByAccountScope()
        {
            var accountA = new RequestConfig { autoInjectToken = false, requestScope = "account:A" };
            var accountB = new RequestConfig { autoInjectToken = false, requestScope = "account:B" };
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            Task<Texture2D> a = HttpImageDownload.DownloadTextureAsync(_url, default, accountA).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext first = accept.Result;
            accept = _server.GetContextAsync();
            Task<Texture2D> b = HttpImageDownload.DownloadTextureAsync(_url, default, accountB).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            ReplyImage(first, Color.red);
            ReplyImage(accept.Result, Color.green);
            yield return WaitFor(() => a.IsCompleted && b.IsCompleted);
            Assert.That(a.Result, Is.Not.Null);
            Assert.That(b.Result, Is.Not.Null);
            Assert.That(a.Result, Is.Not.SameAs(b.Result));
            Assert.That(a.Result.GetPixel(0, 0).r, Is.GreaterThan(0.9f));
            Assert.That(b.Result.GetPixel(0, 0).g, Is.GreaterThan(0.9f));
            Task<Texture2D> cachedA = HttpImageDownload.DownloadTextureAsync(_url, default, accountA).AsTask();
            Task<Texture2D> cachedB = HttpImageDownload.DownloadTextureAsync(_url, default, accountB).AsTask();
            yield return WaitFor(() => cachedA.IsCompleted && cachedB.IsCompleted);
            Assert.That(cachedA.Result, Is.SameAs(a.Result));
            Assert.That(cachedB.Result, Is.SameAs(b.Result));
            HttpImageDownload.ClearCache(_url, accountA);
            Task<Texture2D> stillB = HttpImageDownload.DownloadTextureAsync(_url, default, accountB).AsTask();
            yield return WaitFor(() => stillB.IsCompleted);
            Assert.That(stillB.Result, Is.SameAs(b.Result));
        }

        [UnityTest]
        public IEnumerator ChangingAccountCancelsAnOldSharedImageDownload()
        {
            HttpKit.SetRequestScope("account:A");
            Task<HttpListenerContext> accept = _server.GetContextAsync();
            Task<Texture2D> a = HttpImageDownload.DownloadTextureAsync(_url).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext old = accept.Result;
            HttpKit.SetRequestScope("account:B");
            yield return WaitFor(() => a.IsCompleted);
            Assert.That(a.Result, Is.Null);
            accept = _server.GetContextAsync();
            Task<Texture2D> b = HttpImageDownload.DownloadTextureAsync(_url).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            ReplyImage(accept.Result, Color.green);
            old.Response.Close();
            yield return WaitFor(() => b.IsCompleted);
            Assert.That(b.Result, Is.Not.Null);
            Assert.That(b.Result.GetPixel(0, 0).g, Is.GreaterThan(0.9f));
        }

        [UnityTest]
        public IEnumerator BaseUrlAndDefaultHeadersApplyAndPerRequestOverridesWork()
        {
            HttpKit.SetBaseUrl(_url.TrimEnd('/'));
            HttpKit.SetDefaultHeader("X-Client-Ver", "2.0.0");
            HttpKit.SetDefaultHeader("X-Override", "default");

            Task<HttpListenerContext> accept = _server.GetContextAsync();
            var config = new RequestConfig
            {
                headers = new Dictionary<string, string> { ["X-Override"] = "custom" }
            };
            Task<HttpResponse> req = HttpKit.SendAsync("GET", "profile/me", config: config).AsTask();
            yield return WaitFor(() => accept.IsCompleted);
            HttpListenerContext ctx = accept.Result;
            Assert.That(ctx.Request.Url.AbsolutePath, Is.EqualTo("/scope/profile/me"));
            Assert.That(ctx.Request.Headers["X-Client-Ver"], Is.EqualTo("2.0.0"));
            Assert.That(ctx.Request.Headers["X-Override"], Is.EqualTo("custom"));
            Reply(ctx, "ok");
            yield return WaitFor(() => req.IsCompleted);
            Assert.That(req.Result.isSuccess, Is.True);
            Assert.That(req.Result.errorKind, Is.EqualTo(HttpErrorKind.None));
            Assert.That(req.Result.responseText, Is.EqualTo("ok"));
        }

        [UnityTest]
        public IEnumerator InterceptorHandles401RefreshAndReplayWithinSameAccount()
        {
            HttpKit.SetAuthContext("account:A", "expired-token");
            var interceptor = new TokenRefreshTestInterceptor("account:A", "refreshed-token");
            HttpKit.AddInterceptor(interceptor);

            Task<HttpListenerContext> firstAccept = _server.GetContextAsync();
            Task<HttpResponse> req = HttpKit.SendAsync("GET", _url).AsTask();
            yield return WaitFor(() => firstAccept.IsCompleted);
            HttpListenerContext firstCtx = firstAccept.Result;
            Assert.That(firstCtx.Request.Headers["Authorization"], Is.EqualTo("Bearer expired-token"));
            Assert.That(firstCtx.Request.Headers["X-Intercepted"], Is.EqualTo("yes"));

            Task<HttpListenerContext> secondAccept = _server.GetContextAsync();
            ReplyStatus(firstCtx, 401, "unauthorized");

            yield return WaitFor(() => secondAccept.IsCompleted);
            HttpListenerContext secondCtx = secondAccept.Result;
            Assert.That(secondCtx.Request.Headers["Authorization"], Is.EqualTo("Bearer refreshed-token"));
            Reply(secondCtx, "authorized-ok");

            yield return WaitFor(() => req.IsCompleted);
            Assert.That(req.Result.isSuccess, Is.True);
            Assert.That(req.Result.responseText, Is.EqualTo("authorized-ok"));
            Assert.That(HttpKit.GetAuthToken(), Is.EqualTo("refreshed-token"));
        }

        [UnityTest]
        public IEnumerator AccountSwitchDuring401RefreshBlocksStaleTokenOverwriteAndStaleReplay()
        {
            HttpKit.SetAuthContext("account:A", "token-A-old");
            var releaseRefresh = new UniTaskCompletionSource();
            var interceptor = new DelayedRefreshTestInterceptor("account:A", "token-A-stale-new", releaseRefresh);
            HttpKit.AddInterceptor(interceptor);

            Task<HttpListenerContext> firstAccept = _server.GetContextAsync();
            Task<HttpResponse> reqA = HttpKit.SendAsync("GET", _url).AsTask();
            yield return WaitFor(() => firstAccept.IsCompleted);
            ReplyStatus(firstAccept.Result, 401, "expired");

            // 等待拦截器进入异步刷新阶段，然后模拟账号 A 退出并登录账号 B
            yield return WaitFor(() => interceptor.EnteredRefresh);
            HttpKit.Logout(cancelPendingRequests: false);
            HttpKit.SetAuthContext("account:B", "token-B-valid");
            releaseRefresh.TrySetResult();

            yield return WaitFor(() => reqA.IsCompleted);
            Assert.That(interceptor.RefreshAccepted, Is.False,
                "账号切换后，旧账号的 TryRefreshAuthToken 必须被拒绝，防止覆盖新账号 Token。");
            Assert.That(HttpKit.GetAuthToken(), Is.EqualTo("token-B-valid"));
            Assert.That(HttpKit.GetRequestScope(), Is.EqualTo("account:B"));
            Assert.That(reqA.Result.isSuccess, Is.False);
            Assert.That(reqA.Result.errorKind, Is.EqualTo(HttpErrorKind.Cancelled));
        }

        [UnityTest]
        public IEnumerator RetryPolicyRetriesTransient503UntilSuccess()
        {
            var config = new RequestConfig
            {
                retryPolicy = HttpRetryPolicy.CreateDefault(maxRetries: 2, initialDelaySeconds: 0.02f)
            };
            Task<HttpListenerContext> firstAccept = _server.GetContextAsync();
            Task<HttpResponse> req = HttpKit.SendAsync("GET", _url, config: config).AsTask();
            yield return WaitFor(() => firstAccept.IsCompleted);
            Task<HttpListenerContext> secondAccept = _server.GetContextAsync();
            ReplyStatus(firstAccept.Result, 503, "busy");

            yield return WaitFor(() => secondAccept.IsCompleted);
            Reply(secondAccept.Result, "recovered");

            yield return WaitFor(() => req.IsCompleted);
            Assert.That(req.Result.isSuccess, Is.True);
            Assert.That(req.Result.responseText, Is.EqualTo("recovered"));
            Assert.That(req.Result.attemptCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator ExternalCancellationTokenAndBinaryRoundtripAndAtomicResumeDownloadWork()
        {
            // 1. External CancellationToken
            using (var externalCts = new CancellationTokenSource())
            {
                Task<HttpListenerContext> acceptCancel = _server.GetContextAsync();
                var cancelConfig = new RequestConfig { cancellationToken = externalCts.Token };
                Task<HttpResponse> cancelledReq = HttpKit.SendAsync("GET", _url, config: cancelConfig).AsTask();
                yield return WaitFor(() => acceptCancel.IsCompleted);
                externalCts.Cancel();
                yield return WaitFor(() => cancelledReq.IsCompleted);
                Assert.That(cancelledReq.Result.isSuccess, Is.False);
                Assert.That(cancelledReq.Result.errorKind, Is.EqualTo(HttpErrorKind.Cancelled));
                acceptCancel.Result.Response.Close();
            }

            // 2. Binary SendBytesAsync + responseBytes
            byte[] payload = { 1, 2, 3, 250, 255 };
            Task<HttpListenerContext> acceptBin = _server.GetContextAsync();
            Task<HttpResponse> binReq = HttpKit.SendBytesAsync("POST", _url, payload).AsTask();
            yield return WaitFor(() => acceptBin.IsCompleted);
            HttpListenerContext binCtx = acceptBin.Result;
            using (var ms = new MemoryStream())
            {
                binCtx.Request.InputStream.CopyTo(ms);
                byte[] echoed = ms.ToArray();
                Assert.That(echoed, Is.EqualTo(payload));
                binCtx.Response.StatusCode = 200;
                binCtx.Response.ContentLength64 = echoed.Length;
                binCtx.Response.OutputStream.Write(echoed, 0, echoed.Length);
                binCtx.Response.Close();
            }
            yield return WaitFor(() => binReq.IsCompleted);
            Assert.That(binReq.Result.isSuccess, Is.True);
            Assert.That(binReq.Result.responseBytes, Is.EqualTo(payload));

            // 3. Atomic DownloadFileAsync with Range 206 resume
            string tempDir = Path.Combine(Path.GetTempPath(), "StellarHttpTest_" + Guid.NewGuid().ToString("N"));
            string targetFile = Path.Combine(tempDir, "bundle.bin");
            Directory.CreateDirectory(tempDir);
            try
            {
                File.WriteAllBytes(targetFile + ".tmp", Encoding.UTF8.GetBytes("HELLO-"));
                Task<HttpListenerContext> acceptDl = _server.GetContextAsync();
                Task<bool> dlTask = HttpKit.DownloadFileAsync(_url, targetFile, resumeIfPartial: true).AsTask();
                yield return WaitFor(() => acceptDl.IsCompleted);
                HttpListenerContext dlCtx = acceptDl.Result;
                Assert.That(dlCtx.Request.Headers["Range"], Is.EqualTo("bytes=6-"));
                byte[] tail = Encoding.UTF8.GetBytes("WORLD");
                dlCtx.Response.StatusCode = 206;
                dlCtx.Response.ContentLength64 = tail.Length;
                dlCtx.Response.OutputStream.Write(tail, 0, tail.Length);
                dlCtx.Response.Close();

                yield return WaitFor(() => dlTask.IsCompleted);
                Assert.That(dlTask.Result, Is.True);
                Assert.That(File.Exists(targetFile), Is.True);
                Assert.That(File.Exists(targetFile + ".tmp"), Is.False);
                Assert.That(File.ReadAllText(targetFile, Encoding.UTF8), Is.EqualTo("HELLO-WORLD"));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private sealed class TokenRefreshTestInterceptor : IHttpInterceptor
        {
            private readonly string _scope;
            private readonly string _newToken;

            public TokenRefreshTestInterceptor(string scope, string newToken)
            {
                _scope = scope;
                _newToken = newToken;
            }

            public UniTask OnBeforeSendAsync(HttpRequestContext context, CancellationToken cancellationToken)
            {
                context.Config.headers["X-Intercepted"] = "yes";
                return UniTask.CompletedTask;
            }

            public async UniTask<HttpResponse> OnAfterReceiveAsync(HttpRequestContext context, HttpResponse response,
                CancellationToken cancellationToken)
            {
                if (response.responseCode == 401 && context.ReplayCount == 0)
                {
                    if (HttpKit.TryRefreshAuthToken(_scope, _newToken))
                    {
                        return await context.ResendAsync(cancellationToken);
                    }
                }

                return response;
            }
        }

        private sealed class DelayedRefreshTestInterceptor : IHttpInterceptor
        {
            private readonly string _scope;
            private readonly string _newToken;
            private readonly UniTaskCompletionSource _gate;
            public bool EnteredRefresh { get; private set; }
            public bool RefreshAccepted { get; private set; }

            public DelayedRefreshTestInterceptor(string scope, string newToken, UniTaskCompletionSource gate)
            {
                _scope = scope;
                _newToken = newToken;
                _gate = gate;
            }

            public UniTask OnBeforeSendAsync(HttpRequestContext context, CancellationToken cancellationToken)
            {
                return UniTask.CompletedTask;
            }

            public async UniTask<HttpResponse> OnAfterReceiveAsync(HttpRequestContext context, HttpResponse response,
                CancellationToken cancellationToken)
            {
                if (response.responseCode == 401 && context.ReplayCount == 0)
                {
                    EnteredRefresh = true;
                    await _gate.Task;
                    RefreshAccepted = HttpKit.TryRefreshAuthToken(_scope, _newToken);
                    return await context.ResendAsync(CancellationToken.None);
                }

                return response;
            }
        }

        private static void ReplyStatus(HttpListenerContext context, int statusCode, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            context.Response.StatusCode = statusCode;
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }

        private static void ReplyImage(HttpListenerContext context, Color color)
        {
            var image = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            image.SetPixel(0, 0, color);
            image.Apply();
            byte[] bytes = image.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(image);
            context.Response.StatusCode = 200;
            context.Response.ContentType = "image/png";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }

        private static IEnumerator WaitFor(Func<bool> complete)
        {
            var timeout = Stopwatch.StartNew();
            while (!complete() && timeout.Elapsed.TotalSeconds < 10) yield return null;
            Assert.That(complete(), Is.True, "Local HTTP test did not finish within 10 seconds.");
        }

        private static void Reply(HttpListenerContext context, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            context.Response.StatusCode = 200;
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }
    }
}
