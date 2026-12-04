using System.Collections.Concurrent;
using System.Net;
using System.Text;
using ConvertApiDotNet.Interface;
using ConvertApiDotNet.Services;

namespace ConvertApiDotNet.Tests;

// Which server and token a request goes to: an instance created with ConvertApiOptions uses its own, so one process
// can call the EU server for some customers and another server for others at the same time; every other instance
// uses the static ConvertApi.ApiBaseUri and ConvertApi.ApiToken, as before. The tests change the static server,
// token and client, so they restore all three and must not run in parallel with other tests.
[NonParallelizable]
public class BaseUriTests
{
    private const string Docx = "document.docx";

    private string? _savedToken;
    private string _savedBaseUri = "";
    private IConvertApiHttpClient? _savedClient;
    private string _dir = "";
    private RecordingServer _server = null!;

    [SetUp]
    public void SetUp()
    {
        _savedToken = ConvertApi.ApiToken;
        _savedBaseUri = ConvertApi.ApiBaseUri;
        _savedClient = ConvertApi.GetClient();

        _dir = Path.Combine(Path.GetTempPath(), "ConvertApi.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Docx), "not really a docx");

        _server = new RecordingServer();
        // Installs the fake as the shared client, with a static token.
        _ = new ConvertApi("static-token", new FakeClient(_server));
    }

    [TearDown]
    public void TearDown()
    {
        _ = new ConvertApi(_savedToken!, _savedClient!);
        ConvertApi.ApiBaseUri = _savedBaseUri;
        Directory.Delete(_dir, recursive: true);
        _server.Dispose();
    }

    private string DocxPath => Path.Combine(_dir, Docx);

    [Test]
    public async Task TwoInstancesWithDifferentServersEachCallTheirOwnAtTheSameTime()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        var other = new ConvertApi(new ConvertApiOptions { BaseUri = new Uri("https://other.example.com"), ApiToken = "other-token" });

        // The server holds every request until all six first requests (four uploads, two user calls) from both
        // instances are in flight at once; neither instance may see the other's server or token.
        _server.Hold();
        var calls = Task.WhenAll(
            eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, DocxPath)),
            other.ConvertAsync("docx", "pdf", new ConvertApiFileParam(other, DocxPath)),
            eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, new Uri("https://example.com/a.docx"))),
            other.ConvertAsync("docx", "pdf", new ConvertApiFileParam(other, new MemoryStream("x"u8.ToArray()), Docx)),
            eu.GetUserAsync(),
            other.GetUserAsync());
        await _server.WaitUntilPending(6);
        Assert.That(calls.IsCompleted, Is.False);
        Assert.That(_server.Requests.Select(r => r.Split(' ')[0]).Distinct(),
            Is.EquivalentTo(new[] { "eu-v2.convertapi.com", "other.example.com" }), "both instances must be in flight");
        _server.Release();
        await calls;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_server.RequestsTo("eu-v2.convertapi.com"), Is.EquivalentTo(new[]
            {
                "POST /upload eu-token", "POST /convert/docx/to/pdf eu-token",
                "POST /upload eu-token", "POST /convert/docx/to/pdf eu-token",
                "GET /user eu-token",
            }));
            Assert.That(_server.RequestsTo("other.example.com"), Is.EquivalentTo(new[]
            {
                "POST /upload other-token", "POST /convert/docx/to/pdf other-token",
                "POST /upload other-token", "POST /convert/docx/to/pdf other-token",
                "GET /user other-token",
            }));
            Assert.That(_server.Requests, Has.Count.EqualTo(10), "no request may go anywhere else");
            // Creating them changed nothing static.
            Assert.That(ConvertApi.ApiBaseUri, Is.EqualTo(_savedBaseUri));
            Assert.That(ConvertApi.ApiToken, Is.EqualTo("static-token"));
        }
    }

    [Test]
    public async Task WithoutOptionsTheDefaultServerStillApplies()
    {
        var convertApi = new ConvertApi("code-token");

        await convertApi.ConvertAsync("docx", "pdf", new ConvertApiFileParam(DocxPath));
        await convertApi.GetUserAsync();

        Assert.That(_server.RequestsTo("v2.convertapi.com"), Is.EqualTo(new[]
        {
            "POST /upload code-token", "POST /convert/docx/to/pdf code-token", "GET /user code-token",
        }));
        Assert.That(ConvertApi.ApiBaseUri, Is.EqualTo("https://v2.convertapi.com"));
    }

    [Test]
    public async Task WithoutOptionsAChangedStaticServerStillApplies()
    {
        ConvertApi.ApiBaseUri = "https://static.example.com";
        // An instance with its own server next to it does not change where the others go.
        _ = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu });

        await new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(DocxPath));
        await new ConvertApi().GetUserAsync();

        Assert.That(_server.RequestsTo("static.example.com"), Is.EqualTo(new[]
        {
            "POST /upload static-token", "POST /convert/docx/to/pdf static-token", "GET /user static-token",
        }));
        Assert.That(_server.Requests, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task SettingsLeftOutOfTheOptionsFallBackToTheStaticOnes()
    {
        ConvertApi.ApiBaseUri = "https://static.example.com";
        var tokenOnly = new ConvertApi(new ConvertApiOptions { ApiToken = "own-token" });
        var serverOnly = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu });

        await tokenOnly.GetUserAsync();
        await serverOnly.GetUserAsync();

        Assert.That(_server.Requests, Is.EqualTo(new[]
        {
            "static.example.com GET /user own-token",
            "eu-v2.convertapi.com GET /user static-token",
        }));
    }

    [Test]
    public async Task AnInstanceWithItsOwnHttpClientSendsThroughIt()
    {
        using var ownServer = new RecordingServer();
        var convertApi = new ConvertApi(new ConvertApiOptions
        {
            BaseUri = ConvertApiServers.Eu,
            ApiToken = "eu-token",
            HttpClient = new FakeClient(ownServer),
        });

        await convertApi.ConvertAsync("docx", "pdf", new ConvertApiFileParam(convertApi, DocxPath));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ownServer.Requests, Is.EqualTo(new[]
            {
                "eu-v2.convertapi.com POST /upload eu-token",
                "eu-v2.convertapi.com POST /convert/docx/to/pdf eu-token",
            }));
            Assert.That(_server.Requests, Is.Empty, "the shared client must not be used");
        }
    }

    [Test]
    public async Task ConverterInformationComesFromTheInstanceServer()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });

        var catalog = new ConverterCatalog(eu);
        await catalog.Reload();
#pragma warning disable CS0618 // GetConverterInfo is obsolete, but still sends a request.
        await eu.GetConverterInfo("docx", "pdf");
#pragma warning restore CS0618

        using (Assert.EnterMultipleScope())
        {
            Assert.That(catalog.GetConverter("docx", "pdf"), Is.Not.Null);
            Assert.That(_server.Requests, Is.EqualTo(new[]
            {
                "eu-v2.convertapi.com GET /info/openapi ",
                "eu-v2.convertapi.com GET /info/openapi/docx/to/pdf eu-token",
            }));
        }
    }

    [Test]
    public async Task AFileUploadedToAnotherServerIsRefusedBeforeConverting()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        // Created without the instance, so it uploads to the static server.
        var file = new ConvertApiFileParam(DocxPath);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => eu.ConvertAsync("docx", "pdf", file));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.Contain("https://v2.convertapi.com"));
            Assert.That(error.Message, Does.Contain("https://eu-v2.convertapi.com"));
            Assert.That(error.Message, Does.Contain("new ConvertApiFileParam(convertApi, path)"));
        }
        await file.GetUploadedFileAsync();
        Assert.That(_server.Requests, Is.EqualTo(new[] { "v2.convertapi.com POST /upload static-token" }),
            "nothing may be converted");
    }

    [Test]
    public async Task AChangeToTheStaticServerDuringAnUploadDoesNotMoveTheConversion()
    {
        // Own token, static server: the conversion must go where the upload went, even if ApiBaseUri changes while
        // the upload is still running.
        var convertApi = new ConvertApi(new ConvertApiOptions { ApiToken = "own-token" });
        _server.Hold();
        var file = new ConvertApiFileParam(convertApi, DocxPath);
        var conversion = convertApi.ConvertAsync("docx", "pdf", file);
        await _server.WaitUntilPending(1);

        ConvertApi.ApiBaseUri = "https://moved.example.com";
        _server.Release();
        await conversion;

        Assert.That(_server.Requests, Is.EqualTo(new[]
        {
            "v2.convertapi.com POST /upload own-token",
            "v2.convertapi.com POST /convert/docx/to/pdf own-token",
        }));
    }

    [Test]
    public async Task AFileIdGivenWithAnInstanceStaysOnThatInstanceServer()
    {
        const string fileId = "0123456789abcdef0123456789abcdef";
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        var global = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Global, ApiToken = "global-token" });

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            global.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, fileId)));
        await eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, fileId));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.Contain("is on https://eu-v2.convertapi.com"));
            // No upload for a FileId, and only the EU conversion was sent.
            Assert.That(_server.Requests, Is.EqualTo(new[] { "eu-v2.convertapi.com POST /convert/docx/to/pdf eu-token" }));
        }
    }

    [Test]
    public async Task AResultIsConvertedFurtherOnlyOnTheServerThatProducedIt()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        var global = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Global, ApiToken = "global-token" });
        var euResult = await eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, DocxPath));

        var oneFile = await Assert.ThrowsAsync<ArgumentException>(() =>
            global.ConvertAsync("docx", "pdf", new ConvertApiFileParam(euResult.Files[0])));
        var wholeResponse = await Assert.ThrowsAsync<ArgumentException>(() =>
            global.ConvertAsync("docx", "pdf", new ConvertApiFileParam(euResult)));
        // Without settings of its own, the converting instance is still refused: the result came from the EU instance.
        var staticInstance = await Assert.ThrowsAsync<ArgumentException>(() =>
            new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(euResult)));
        await eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(euResult));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(oneFile!.Message, Does.Contain("is on https://eu-v2.convertapi.com"));
            Assert.That(wholeResponse!.Message, Does.Contain("converts on https://v2.convertapi.com"));
            Assert.That(staticInstance, Is.Not.Null);
            Assert.That(_server.Requests, Is.EqualTo(new[]
            {
                "eu-v2.convertapi.com POST /upload eu-token",
                "eu-v2.convertapi.com POST /convert/docx/to/pdf eu-token",
                "eu-v2.convertapi.com POST /convert/docx/to/pdf eu-token",
            }), "nothing may be sent to another server");
        }
    }

    [Test]
    public async Task AnUploadedFileIsReusedOnlyOnTheServerItWasUploadedTo()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        var global = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Global, ApiToken = "global-token" });
        var uploaded = await new ConvertApiFileParam(eu, DocxPath).GetUploadedFileAsync();

        var onGlobal = await Assert.ThrowsAsync<ArgumentException>(() =>
            global.ConvertAsync("docx", "pdf", new ConvertApiFileParam(uploaded)));
        var onStatic = await Assert.ThrowsAsync<ArgumentException>(() =>
            new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(uploaded)));
        await eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(uploaded));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onGlobal!.Message, Does.Contain("is on https://eu-v2.convertapi.com"));
            Assert.That(onStatic, Is.Not.Null);
            Assert.That(_server.Requests, Is.EqualTo(new[]
            {
                "eu-v2.convertapi.com POST /upload eu-token",
                "eu-v2.convertapi.com POST /convert/docx/to/pdf eu-token",
            }), "nothing may be sent to another server");
        }
    }

    [Test]
    public async Task AConversionInBetweenKeepsTheServerRestriction()
    {
        var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = "eu-token" });
        var file = new ConvertApiFileParam(eu, DocxPath);
        // An instance without settings converts the EU file on the EU server, which is allowed...
        ConvertApi.ApiBaseUri = "https://eu-v2.convertapi.com";
        var intermediate = await new ConvertApi().ConvertAsync("docx", "pdf", file);
        // ...but its result stays tied to the EU server after the static server changes.
        ConvertApi.ApiBaseUri = "https://v2.convertapi.com";

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(intermediate)));

        Assert.That(_server.Requests.Where(r => r.StartsWith("v2.", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public async Task WithOnlyStaticSettingsAResultIsConvertedFurtherAsBefore()
    {
        var first = await new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(DocxPath));
        ConvertApi.ApiBaseUri = "https://static.example.com";

        await new ConvertApi().ConvertAsync("docx", "pdf", new ConvertApiFileParam(first));

        Assert.That(_server.Requests.Last(), Is.EqualTo("static.example.com POST /convert/docx/to/pdf static-token"));
    }

    [Test]
    public void TheServerListMatchesTheDocumentedHosts()
    {
        var hosts = new[]
        {
            ConvertApiServers.Global, ConvertApiServers.Eu, ConvertApiServers.Uk, ConvertApiServers.Us,
            ConvertApiServers.Ca, ConvertApiServers.As, ConvertApiServers.Jp, ConvertApiServers.Au,
        }.Select(u => u.GetLeftPart(UriPartial.Authority));

        Assert.That(hosts, Is.EqualTo(new[]
        {
            "https://v2.convertapi.com", "https://eu-v2.convertapi.com", "https://uk-v2.convertapi.com",
            "https://us-v2.convertapi.com", "https://ca-v2.convertapi.com", "https://as-v2.convertapi.com",
            "https://jp-v2.convertapi.com", "https://au-v2.convertapi.com",
        }));
        Assert.That(ConvertApiServers.Global.GetLeftPart(UriPartial.Authority), Is.EqualTo(_savedBaseUri));
    }

    [Test]
    public void ABaseUriThatIsNotAnAbsoluteHttpUriIsRefused()
    {
        Assert.Throws<ArgumentException>(() => _ = new ConvertApi(new ConvertApiOptions { BaseUri = new Uri("/relative", UriKind.Relative) }));
        Assert.Throws<ArgumentException>(() => _ = new ConvertApi(new ConvertApiOptions { BaseUri = new Uri("ftp://eu-v2.convertapi.com") }));
        Assert.Throws<ArgumentNullException>(() => _ = new ConvertApi((ConvertApiOptions)null!));
        Assert.Throws<ArgumentNullException>(() => _ = new ConvertApiFileParam((ConvertApi)null!, DocxPath));
    }

    private sealed class FakeClient(HttpMessageHandler handler) : IConvertApiHttpClient
    {
        public HttpClient Client { get; } = new(handler);
    }

    // Answers the upload, convert, user and info requests the way the API does, and records each request as
    // "host METHOD /path token".
    private sealed class RecordingServer : HttpMessageHandler
    {
        private const string OpenApi =
            """{"openapi":"3.0.1","info":{"title":"ConvertAPI","version":"2"},"paths":{"/convert/docx/to/pdf":{"post":{"summary":"DOCX to PDF","responses":{"200":{"description":"OK"}}}}}}""";

        private readonly ConcurrentQueue<string> _requests = new();
        private readonly object _sync = new();
        private TaskCompletionSource _gate = CompletedGate();
        private int _pending;
        private (int Count, TaskCompletionSource Reached)? _waiter;

        private static TaskCompletionSource CompletedGate()
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            gate.SetResult();
            return gate;
        }

        // Holds every request from now on until Release, so requests from several callers are in flight at once.
        public void Hold()
        {
            lock (_sync)
                _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void Release()
        {
            lock (_sync)
                _gate.TrySetResult();
        }

        // Completes once this many requests are held at the same time; fails the test after 10 seconds.
        public async Task WaitUntilPending(int count)
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sync)
            {
                if (_pending >= count)
                    return;
                _waiter = (count, reached);
            }
            if (await Task.WhenAny(reached.Task, Task.Delay(TimeSpan.FromSeconds(10))) != reached.Task)
                Assert.Fail($"Expected {count} requests in flight, saw {_pending}: {string.Join(", ", Requests)}");
        }

        public List<string> Requests => _requests.ToList();

        public List<string> RequestsTo(string host) =>
            Requests.Where(r => r.StartsWith(host + " ", StringComparison.Ordinal)).Select(r => r[(host.Length + 1)..]).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            _requests.Enqueue($"{uri.Host} {request.Method} {uri.AbsolutePath} {request.Headers.Authorization?.Parameter}");

            Task gate;
            lock (_sync)
            {
                gate = _gate.Task;
                if (!gate.IsCompleted)
                {
                    _pending++;
                    if (_waiter is { } waiter && _pending >= waiter.Count)
                        waiter.Reached.TrySetResult();
                }
            }
            await gate;
            var json = uri.AbsolutePath switch
            {
                "/upload" => $$"""{"FileId":"0123456789abcdef0123456789abcdef","FileName":"document.docx","FileExt":"docx","Url":"https://{{uri.Host}}/d/0123456789abcdef0123456789abcdef"}""",
                "/convert/docx/to/pdf" => $$"""{"ConversionCost":1,"Files":[{"FileName":"document.pdf","FileExt":"pdf","FileSize":3,"Url":"https://{{uri.Host}}/d/test/document.pdf"}]}""",
                "/user" => """{"Active":true}""",
                "/info/openapi" or "/info/openapi/docx/to/pdf" => OpenApi,
                _ => throw new InvalidOperationException($"Unexpected request: {request.Method} {uri}"),
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
