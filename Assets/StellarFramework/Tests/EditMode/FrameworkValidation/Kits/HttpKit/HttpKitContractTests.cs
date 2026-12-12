using NUnit.Framework;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class HttpKitContractTests
    {
        [Test]
        public void RetryPolicyRetriesOnlyTransientErrorsAndRespectsMaxRetries()
        {
            HttpRetryPolicy policy = HttpRetryPolicy.CreateDefault(maxRetries: 2, initialDelaySeconds: 0.5f);

            var transient503 = new HttpResponse
            {
                isSuccess = false,
                responseCode = 503,
                errorKind = HttpErrorKind.ProtocolError
            };
            var badRequest400 = new HttpResponse
            {
                isSuccess = false,
                responseCode = 400,
                errorKind = HttpErrorKind.ProtocolError
            };
            var cancelled = new HttpResponse
            {
                isSuccess = false,
                errorKind = HttpErrorKind.Cancelled
            };
            var duplicate = new HttpResponse
            {
                isSuccess = false,
                errorKind = HttpErrorKind.DuplicateRejected
            };
            var networkErr = new HttpResponse
            {
                isSuccess = false,
                errorKind = HttpErrorKind.NetworkError
            };

            Assert.That(policy.ShouldRetry(transient503, 0), Is.True);
            Assert.That(policy.ShouldRetry(transient503, 1), Is.True);
            Assert.That(policy.ShouldRetry(transient503, 2), Is.False);
            Assert.That(policy.ShouldRetry(badRequest400, 0), Is.False);
            Assert.That(policy.ShouldRetry(cancelled, 0), Is.False);
            Assert.That(policy.ShouldRetry(duplicate, 0), Is.False);
            Assert.That(policy.ShouldRetry(networkErr, 0), Is.True);
            Assert.That(HttpRetryPolicy.None.ShouldRetry(transient503, 0), Is.False);
        }

        [Test]
        public void RetryPolicyComputesExponentialBackoffWithMaxCap()
        {
            var policy = new HttpRetryPolicy
            {
                MaxRetries = 5,
                InitialDelaySeconds = 0.5f,
                BackoffMultiplier = 2f,
                MaxDelaySeconds = 1.5f
            };

            Assert.That(policy.GetDelaySeconds(0), Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(policy.GetDelaySeconds(1), Is.EqualTo(1.0f).Within(0.001f));
            Assert.That(policy.GetDelaySeconds(2), Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(policy.GetDelaySeconds(3), Is.EqualTo(1.5f).Within(0.001f));
        }

        [Test]
        public void AuthTokenValidatorRejectsBlankAndHeaderInjectionTokens()
        {
            Assert.That(HttpKit.IsValidAuthToken(null), Is.False);
            Assert.That(HttpKit.IsValidAuthToken(""), Is.False);
            Assert.That(HttpKit.IsValidAuthToken("   "), Is.False);
            Assert.That(HttpKit.IsValidAuthToken("abc\r\nX-Injected: 1"), Is.False);
            Assert.That(HttpKit.IsValidAuthToken("abc\ndef"), Is.False);
            Assert.That(HttpKit.IsValidAuthToken("valid.jwt.token-123"), Is.True);
        }
    }
}
