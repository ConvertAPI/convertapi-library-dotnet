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

        // Interleaved on purpose: neither instance may see the other's server or token.
        await Task.WhenAll(
            eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, DocxPath)),
            other.ConvertAsync("docx", "pdf", new ConvertApiFileParam(other, DocxPath)),
            eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, new Uri("https://example.com/a.docx"))),
            other.ConvertAsync("docx", "pdf", new ConvertApiFileParam(other, new MemoryStream("x"u8.ToArray()), Docx)),
            eu.GetUserAsync(),
            other.GetUserAsync());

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

        public List<string> Requests => _requests.ToList();

        public List<string> RequestsTo(string host) =>
            Requests.Where(r => r.StartsWith(host + " ", StringComparison.Ordinal)).Select(r => r[(host.Length + 1)..]).ToList();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            _requests.Enqueue($"{uri.Host} {request.Method} {uri.AbsolutePath} {request.Headers.Authorization?.Parameter}");
            var json = uri.AbsolutePath switch
            {
                "/upload" => """{"FileId":"0123456789abcdef0123456789abcdef","FileName":"document.docx","FileExt":"docx"}""",
                "/convert/docx/to/pdf" => $$"""{"ConversionCost":1,"Files":[{"FileName":"document.pdf","FileExt":"pdf","FileSize":3,"Url":"https://{{uri.Host}}/d/test/document.pdf"}]}""",
                "/user" => """{"Active":true}""",
                "/info/openapi" or "/info/openapi/docx/to/pdf" => OpenApi,
                _ => throw new InvalidOperationException($"Unexpected request: {request.Method} {uri}"),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
