using System.Net;
using System.Text;
using ConvertApiDotNet.Interface;
using ConvertApiDotNet.Services;

namespace ConvertApiDotNet.Tests;

// ConverterCatalog.RefreshInterval: a long-running service keeps the catalog fresh without calling Reload. The server
// is a fake HTTP handler and the catalog's clock is a fake one, so expiry is tested without waiting.
public class ConverterCatalogRefreshTests
{
    private static readonly Uri Server = new("https://v2.convertapi.com");
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private CatalogServer _server = null!;
    private FakeClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _server = new CatalogServer();
        _clock = new FakeClock();
    }

    [TearDown]
    public void TearDown() => _server.Dispose();

    private ConverterCatalog NewCatalog(TimeSpan? refreshInterval) =>
        new(Server, new FakeClient(_server)) { RefreshInterval = refreshInterval, Clock = () => _clock.Now };

    [Test]
    public void ReadsBeforeTheIntervalUseTheLoadedCatalog()
    {
        var catalog = NewCatalog(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Converters = 2;
        _clock.Advance(Interval - TimeSpan.FromTicks(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));
            Assert.That(catalog.GetConverter("docx", "pdf"), Is.Not.Null);
            Assert.That(catalog.GetConvertersByTags(), Has.Count.EqualTo(1));
            Assert.That(catalog.GetTags(), Is.Empty);
            Assert.That(_server.Fetches, Is.EqualTo(1));
        }
    }

    [Test]
    public void TheFirstReadAfterTheIntervalLoadsTheCatalogOnce()
    {
        var catalog = NewCatalog(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Converters = 2;
        _clock.Advance(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
        Assert.That(catalog.GetConverter("pptx", "pdf"), Is.Not.Null);
        Assert.That(_server.Fetches, Is.EqualTo(2));

        // The interval starts again from that load.
        _clock.Advance(Interval - TimeSpan.FromTicks(1));
        catalog.GetAllConverters();
        Assert.That(_server.Fetches, Is.EqualTo(2));
        _clock.Advance(TimeSpan.FromTicks(1));
        catalog.GetAllConverters();
        Assert.That(_server.Fetches, Is.EqualTo(3));
    }

    [Test]
    public async Task ConcurrentReadsAfterTheIntervalLoadOnceAndTheOthersDoNotWait()
    {
        var catalog = NewCatalog(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Converters = 2;
        _clock.Advance(Interval);
        _server.Hold();
        var reads = Enumerable.Range(0, 8).Select(_ => Task.Run(() => catalog.GetAllConverters().Count)).ToList();

        // One read loads and waits for the server; the other seven return the catalog already loaded.
        await _server.WaitUntilPending(1);
        await WaitUntil(() => reads.Count(r => r.IsCompleted) == 7);
        Assert.That(reads.Where(r => r.IsCompleted).Select(r => r.Result), Is.All.EqualTo(1));

        _server.Release();
        var counts = await Task.WhenAll(reads);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(counts.Count(c => c == 2), Is.EqualTo(1));
            Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
            Assert.That(_server.Fetches, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task ConcurrentFirstReadsLoadOnce()
    {
        var catalog = NewCatalog(Interval);
        _server.Hold();
        var reads = Enumerable.Range(0, 8).Select(_ => Task.Run(() => catalog.GetAllConverters().Count)).ToList();

        // With no catalog yet, every read waits for the one load.
        await _server.WaitUntilPending(1);
        Assert.That(reads.Any(r => r.IsCompleted), Is.False);
        _server.Release();

        Assert.That(await Task.WhenAll(reads), Is.All.EqualTo(1));
        Assert.That(_server.Fetches, Is.EqualTo(1));
    }

    [Test]
    public void AFailedRefreshKeepsTheLoadedCatalogAndIsRetriedLater()
    {
        var catalog = NewCatalog(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Failing = true;
        _clock.Advance(Interval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1), "a failed refresh returns the old catalog");
        var requestsAfterFailure = _server.Requests;
        Assert.That(requestsAfterFailure, Is.GreaterThan(1));

        // Reads until the retry delay pass do not try again.
        _clock.Advance(ConverterCatalog.RetryDelayAfterFailure - TimeSpan.FromTicks(1));
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));
        Assert.That(_server.Requests, Is.EqualTo(requestsAfterFailure));

        _server.Failing = false;
        _server.Converters = 2;
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
    }

    [Test]
    public void AFailedRefreshIsRetriedAfterTheIntervalWhenThatIsShorterThanTheRetryDelay()
    {
        var shortInterval = TimeSpan.FromSeconds(5);
        var catalog = NewCatalog(shortInterval);
        catalog.GetAllConverters();

        _server.Failing = true;
        _clock.Advance(shortInterval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Failing = false;
        _server.Converters = 2;
        _clock.Advance(shortInterval);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
    }

    [Test]
    public void WithoutAnIntervalTheCatalogIsNeverLoadedAgainByItself()
    {
        var catalog = NewCatalog(null);
        Assert.That(catalog.RefreshInterval, Is.Null);
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));

        _server.Converters = 2;
        _clock.Advance(TimeSpan.FromDays(365));
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));
        Assert.That(_server.Fetches, Is.EqualTo(1));
    }

    [Test]
    public async Task ReloadStillLoadsAtOnceAndThrowsOnFailureKeepingTheCatalog()
    {
        var catalog = NewCatalog(Interval);
        catalog.GetAllConverters();

        _server.Converters = 2;
        await catalog.Reload();
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));

        _server.Failing = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.Reload());
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
    }

    [Test]
    public void AFailedFirstLoadStillThrows()
    {
        var catalog = NewCatalog(Interval);
        _server.Failing = true;
        Assert.Throws<InvalidOperationException>(() => catalog.GetAllConverters());

        _server.Failing = false;
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheIntervalMustBePositive()
    {
        var catalog = NewCatalog(null);
        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => catalog.RefreshInterval = TimeSpan.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => catalog.RefreshInterval = TimeSpan.FromSeconds(-1));
        }
        catalog.RefreshInterval = Interval;
        Assert.That(catalog.RefreshInterval, Is.EqualTo(Interval));
        catalog.RefreshInterval = null;
        Assert.That(catalog.RefreshInterval, Is.Null);
    }

    [Test]
    public void SettingTheIntervalAfterTheFirstLoadAppliesToThatLoad()
    {
        var catalog = NewCatalog(null);
        catalog.GetAllConverters();
        _clock.Advance(Interval);

        _server.Converters = 2;
        catalog.RefreshInterval = Interval;
        Assert.That(catalog.GetAllConverters(), Has.Count.EqualTo(2));
    }

    // A UI thread or classic ASP.NET request blocked in a synchronous read never runs what is posted to its context.
    // The HTTP continuations must therefore not need that context, or the read never returns.
    [Test]
    public async Task AnExpiredReadOnABlockedSynchronizationContextDoesNotDeadlock()
    {
        var catalog = NewCatalog(Interval);
        catalog.GetAllConverters();
        _server.Converters = 2;
        _clock.Advance(Interval);

        Assert.That(await ReadOnBlockedContext(catalog), Is.EqualTo(2));
    }

    [Test]
    public async Task AFirstReadOnABlockedSynchronizationContextDoesNotDeadlock()
    {
        var catalog = NewCatalog(null);
        Assert.That(await ReadOnBlockedContext(catalog), Is.EqualTo(1));
    }

    // Reads on a thread whose context never runs posted work, while the server answers asynchronously.
    private async Task<int> ReadOnBlockedContext(ConverterCatalog catalog)
    {
        _server.Hold();
        var count = -1;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new BlockedContext());
            count = catalog.GetAllConverters().Count;
        }) { IsBackground = true };
        thread.Start();
        await _server.WaitUntilPending(1);
        _server.Release();
        Assert.That(thread.Join(TimeSpan.FromSeconds(10)), Is.True, "the read deadlocked");
        return count;
    }

    private sealed class BlockedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
        public override void Send(SendOrPostCallback d, object? state) => throw new InvalidOperationException("blocked");
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("timed out");
            await Task.Delay(10);
        }
    }

    private sealed class FakeClock
    {
        public TimeSpan Now { get; private set; } = TimeSpan.FromHours(1);
        public void Advance(TimeSpan by) => Now += by;
    }

    private sealed class FakeClient(HttpMessageHandler handler) : IConvertApiHttpClient
    {
        public HttpClient Client { get; } = new(handler);
    }

    // Serves /info/openapi with the first `Converters` of three converters, or 500 while `Failing`. `Fetches` counts
    // the successful responses, `Requests` every request.
    private sealed class CatalogServer : HttpMessageHandler
    {
        private static readonly string[] Paths = ["/convert/docx/to/pdf", "/convert/pptx/to/pdf", "/convert/xlsx/to/pdf"];

        private readonly object _sync = new();
        private TaskCompletionSource _gate = Completed();
        private int _pending;
        private int _fetches;
        private int _requests;

        public volatile int Converters = 1;
        public volatile bool Failing;

        public int Fetches => Volatile.Read(ref _fetches);
        public int Requests => Volatile.Read(ref _requests);

        private static TaskCompletionSource Completed()
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            gate.SetResult();
            return gate;
        }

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

        public async Task WaitUntilPending(int count) => await WaitUntil(() => Volatile.Read(ref _pending) >= count);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            Task gate;
            lock (_sync)
                gate = _gate.Task;
            Interlocked.Increment(ref _pending);
            try
            {
                await gate;
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }

            if (Failing)
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);

            Interlocked.Increment(ref _fetches);
            var paths = string.Join(",", Paths.Take(Converters).Select(p =>
                "\"" + p + "\":{\"post\":{\"summary\":\"" + p + "\",\"responses\":{\"200\":{\"description\":\"OK\"}}}}"));
            var json = "{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"ConvertAPI\",\"version\":\"2\"},\"paths\":{" + paths + "}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
