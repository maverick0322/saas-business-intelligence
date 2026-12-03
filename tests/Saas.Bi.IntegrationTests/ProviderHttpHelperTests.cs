using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Saas.Bi.Api.Integrations;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class ProviderHttpHelperTests
{
    [Fact]
    public async Task Slow_Body_Read_After_Immediate_Headers_Triggers_Integral_Timeout()
    {
        var headersSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamContent = new SlowStreamingHttpContent(
            onReadAsync: async ct =>
            {
                headersSent.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return 0;
            });

        var client = CreateHttpClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = streamContent }));

        var result = await ProviderHttpHelper.SendGetWithBearerAsync(
            client,
            "TestProvider",
            "/v1/test",
            "jwt-token",
            maxResponseBytes: 4096,
            timeout: TimeSpan.FromMilliseconds(50),
            logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
            cancellationToken: TestContext.Current.CancellationToken);

        await headersSent.Task;
        Assert.Equal(ProviderHttpOutcomeKind.Timeout, result.Kind);
    }

    [Fact]
    public async Task Caller_Cancellation_During_Body_Read_Propagates_OperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        var streamContent = new SlowStreamingHttpContent(
            onReadAsync: async ct =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                await Task.CompletedTask;
                return 0;
            });

        var client = CreateHttpClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = streamContent }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProviderHttpHelper.SendGetWithBearerAsync(
                client,
                "TestProvider",
                "/v1/test",
                "jwt-token",
                maxResponseBytes: 4096,
                timeout: TimeSpan.FromSeconds(5),
                logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
                cancellationToken: cts.Token));
    }

    [Fact]
    public async Task IoException_During_Body_Read_Returns_TransportError()
    {
        var streamContent = new SlowStreamingHttpContent(
            onReadAsync: _ => throw new IOException("Simulated stream reset"));

        var client = CreateHttpClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = streamContent }));

        var result = await ProviderHttpHelper.SendGetWithBearerAsync(
            client,
            "TestProvider",
            "/v1/test",
            "jwt-token",
            maxResponseBytes: 4096,
            timeout: TimeSpan.FromSeconds(5),
            logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProviderHttpOutcomeKind.TransportError, result.Kind);
    }

    [Fact]
    public async Task ContentLength_Exceeding_Limit_Returns_PayloadTooLarge()
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(new string('x', 2048)));
        content.Headers.ContentLength = 2048;

        var client = CreateHttpClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        var result = await ProviderHttpHelper.SendGetWithBearerAsync(
            client,
            "TestProvider",
            "/v1/test",
            "jwt-token",
            maxResponseBytes: 1024,
            timeout: TimeSpan.FromSeconds(5),
            logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProviderHttpOutcomeKind.PayloadTooLarge, result.Kind);
    }

    [Fact]
    public async Task Streaming_Without_ContentLength_Exceeding_Limit_Returns_PayloadTooLarge()
    {
        var chunkedContent = new SlowStreamingHttpContent(
            onReadAsync: _ => Task.FromResult(600),
            maxReads: 3);

        var client = CreateHttpClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = chunkedContent }));

        var result = await ProviderHttpHelper.SendGetWithBearerAsync(
            client,
            "TestProvider",
            "/v1/test",
            "jwt-token",
            maxResponseBytes: 1024,
            timeout: TimeSpan.FromSeconds(5),
            logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProviderHttpOutcomeKind.PayloadTooLarge, result.Kind);
    }

    [Theory]
    [InlineData("//evil.example/v1/auth/me")]
    [InlineData("/\\evil.example/v1/auth/me")]
    [InlineData("https://evil.example/v1/auth/me")]
    [InlineData("v1/auth/me")]
    [InlineData("/v1/auth/me\r\nHost: evil")]
    public async Task Origin_Changing_Or_Malformed_Relative_Uris_Are_Rejected_Before_Sending(string invalidPath)
    {
        var handlerInvoked = false;
        var client = CreateHttpClient((_, _) =>
        {
            handlerInvoked = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ProviderHttpHelper.SendGetWithBearerAsync(
                client,
                "TestProvider",
                invalidPath,
                "jwt-token",
                maxResponseBytes: 4096,
                timeout: TimeSpan.FromSeconds(5),
                logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(handlerInvoked);
    }

    [Fact]
    public async Task SecurePrimaryHandler_Disables_Redirects_Proxy_And_Cookies_And_Rejects_Redirect_Response()
    {
        using var primaryHandler = ProviderHttpHelper.CreateSecurePrimaryHandler();
        Assert.False(primaryHandler.AllowAutoRedirect);
        Assert.False(primaryHandler.UseProxy);
        Assert.False(primaryHandler.UseCookies);

        var redirectCalls = 0;
        var client = CreateHttpClient((_, _) =>
        {
            redirectCalls++;
            var resp = new HttpResponseMessage(HttpStatusCode.Found);
            resp.Headers.Location = new Uri("https://evil.example/steal-token");
            return Task.FromResult(resp);
        });

        var result = await ProviderHttpHelper.SendGetWithBearerAsync(
            client,
            "TestProvider",
            "/v1/test",
            "jwt-token",
            maxResponseBytes: 4096,
            timeout: TimeSpan.FromSeconds(5),
            logger: new InMemoryTestLogger<ProviderHttpHelperTests>(),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, redirectCalls);
        Assert.Equal(ProviderHttpOutcomeKind.Unavailable, result.Kind);
    }

    private static HttpClient CreateHttpClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(new StubHandler(responder))
        {
            BaseAddress = new Uri("https://provider.internal:8443"),
            Timeout = Timeout.InfiniteTimeSpan
        };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class SlowStreamingHttpContent(
        Func<CancellationToken, Task<int>> onReadAsync,
        int maxReads = 1) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.CompletedTask;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new ControlledReadStream(onReadAsync, maxReads));

        private sealed class ControlledReadStream(
            Func<CancellationToken, Task<int>> onReadAsync,
            int maxReads) : Stream
        {
            private int _reads;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_reads >= maxReads)
                {
                    return 0;
                }

                _reads++;
                return await onReadAsync(cancellationToken);
            }
        }
    }
}
