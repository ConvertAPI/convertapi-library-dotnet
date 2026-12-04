using System.Net;
using System.Text;
using ConvertApiDotNet.Interface;
using ConvertApiDotNet.Model;
using ConvertApiDotNet.Services;

namespace ConvertApiDotNet.Tests;

// ConverterParameterDto.Range: the API sends ranges in its x-ca-range extension, with string values. Numeric parameters
// also have minimum/maximum; string ones (FileName, PageRange) have only x-ca-range. Each test serves a one-converter
// OpenAPI document with the parameter under test from a fake HTTP client.
public class ConverterCatalogRangeTests
{
    [Test]
    public void ANumericParameterKeepsItsRange()
    {
        var range = RangeOf("""
            { "type": "integer", "minimum": 10, "maximum": 800, "x-ca-range": { "from": "10", "to": "800" } }
            """);

        Assert.That(range, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(range!.From, Is.EqualTo("10"));
            Assert.That(range.To, Is.EqualTo("800"));
            Assert.That(range.Separators, Is.Null);
            Assert.That(range.ValidateIncrementSequence, Is.Null);
        }
    }

    [Test]
    public void ANumericParameterWithoutTheExtensionUsesMinimumAndMaximumInTheInvariantCulture()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("lt-LT"); // decimal comma
        try
        {
            var range = RangeOf("""{ "type": "number", "minimum": 3.5, "maximum": 10 }""");

            Assert.That(range, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(range!.From, Is.EqualTo("3.5"));
                Assert.That(range.To, Is.EqualTo("10"));
                Assert.That(range.Separators, Is.Null);
                Assert.That(range.ValidateIncrementSequence, Is.Null);
            }
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    // What the API sends today for FileName: a string with only x-ca-range, which is a length limit.
    [Test]
    public void AStringParameterWithOnlyTheExtensionGetsALengthRange()
    {
        var range = RangeOf("""{ "type": "string", "x-ca-range": { "from": "1", "to": "200" } }""", "FileName");

        Assert.That(range, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(range!.From, Is.EqualTo("1"));
            Assert.That(range.To, Is.EqualTo("200"));
            Assert.That(range.Separators, Is.Null);
            Assert.That(range.ValidateIncrementSequence, Is.Null);
        }
    }

    // What the API sends for PageRange once it adds separators: a page range.
    [Test]
    public void APageRangeKeepsItsSeparatorsAndIncrementFlag()
    {
        var range = RangeOf("""
            {
              "type": "string",
              "x-ca-range": { "from": "1", "to": "6000", "separators": ["-"], "validateIncrementSequence": true }
            }
            """, "PageRange");

        Assert.That(range, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(range!.From, Is.EqualTo("1"));
            Assert.That(range.To, Is.EqualTo("6000"));
            Assert.That(range.Separators, Is.EqualTo(new[] { "-" }));
            Assert.That(range.ValidateIncrementSequence, Is.True);
        }
    }

    [Test]
    public void AFalseIncrementFlagIsKept()
    {
        var range = RangeOf("""
            {
              "type": "string",
              "x-ca-range": { "from": "1", "to": "6000", "separators": ["-", ","], "validateIncrementSequence": false }
            }
            """, "PageRange");

        Assert.That(range, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(range!.Separators, Is.EqualTo(new[] { "-", "," }));
            Assert.That(range.ValidateIncrementSequence, Is.False);
        }
    }

    [Test]
    public void AParameterWithoutAnyRangeHasNone()
    {
        Assert.That(RangeOf("""{ "type": "string" }""", "Password"), Is.Null);
    }

    // Serves an OpenAPI document with one converter, docx to pdf, whose only parameter has the given schema, and
    // returns that parameter's range as the catalog reads it.
    private static ConverterParameterRangeDto? RangeOf(string schema, string name = "Parameter")
    {
        var json = $$"""
            {
              "openapi": "3.0.1",
              "info": { "title": "ConvertAPI", "version": "2" },
              "paths": {
                "/convert/docx/to/pdf": {
                  "post": {
                    "requestBody": {
                      "content": {
                        "application/json": { "schema": { "type": "object", "properties": { "{{name}}": {{schema}} } } }
                      }
                    },
                    "responses": { "200": { "description": "OK" } }
                  }
                }
              }
            }
            """;
        var catalog = new ConverterCatalog(new Uri("https://v2.convertapi.com"), new FakeClient(new OpenApiServer(json)));
        var converter = catalog.GetConverter("docx", "pdf");
        Assert.That(converter, Is.Not.Null);
        var parameter = converter!.ConverterParameterGroups.SelectMany(g => g.ConverterParameters).Single();
        Assert.That(parameter.Name, Is.EqualTo(name));
        return parameter.Range;
    }

    private sealed class FakeClient(HttpMessageHandler handler) : IConvertApiHttpClient
    {
        public HttpClient Client { get; } = new(handler);
    }

    private sealed class OpenApiServer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/info/openapi"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
