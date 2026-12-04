using System;
using ConvertApiDotNet.Interface;

namespace ConvertApiDotNet
{
    /// <summary>
    /// Settings for one <see cref="ConvertApi"/> instance, so that one process can call different servers with
    /// different tokens at the same time, for example an EU customer through
    /// <see cref="ConvertApiServers.Eu"/> and another through the global server. A setting left null falls back to
    /// the static one (<see cref="ConvertApi.ApiBaseUri"/>, <see cref="ConvertApi.ApiToken"/> or the
    /// <c>CONVERTAPI_TOKEN</c> environment variable, and the shared HTTP client), read at each request as before.
    /// </summary>
    /// <example>
    /// <code>
    /// var eu = new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = euToken });
    /// await eu.ConvertAsync("docx", "pdf", new ConvertApiFileParam(eu, "file.docx"));
    /// </code>
    /// </example>
    public class ConvertApiOptions
    {
        /// <summary>
        /// The server this instance sends every request to: uploads made through
        /// <see cref="ConvertApiFileParam"/> constructors that take this instance, conversions, user information and
        /// converter information. Null means <see cref="ConvertApi.ApiBaseUri"/>. Must be an absolute http or https URI.
        /// </summary>
        public Uri BaseUri { get; set; }

        /// <summary>
        /// The API token this instance sends. Null or empty means <see cref="ConvertApi.ApiToken"/>, or else the
        /// <c>CONVERTAPI_TOKEN</c> environment variable. Setting it here never changes <see cref="ConvertApi.ApiToken"/>.
        /// </summary>
        public string ApiToken { get; set; }

        /// <summary>
        /// The HTTP client this instance sends its requests with. Null means the shared client returned by
        /// <see cref="ConvertApi.GetClient"/>. Downloading and deleting result files still use the shared client.
        /// </summary>
        public IConvertApiHttpClient HttpClient { get; set; }
    }

    /// <summary>
    /// ConvertAPI servers to use as <see cref="ConvertApiOptions.BaseUri"/>.
    /// See https://www.convertapi.com/docs/servers-location
    /// </summary>
    public static class ConvertApiServers
    {
        /// <summary>
        /// The global server, the default. It routes each request to a location near the caller.
        /// </summary>
        public static readonly Uri Global = new Uri("https://v2.convertapi.com");

        /// <summary>
        /// The server in the European Union, for customers whose files must stay in the EU.
        /// </summary>
        public static readonly Uri Eu = new Uri("https://eu-v2.convertapi.com");
    }
}
