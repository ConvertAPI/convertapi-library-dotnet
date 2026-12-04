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
    /// ConvertAPI servers to use as <see cref="ConvertApiOptions.BaseUri"/>, named after their host names. Every server
    /// but <see cref="Global"/> keeps requests in its region. The list and the locations are from
    /// https://www.convertapi.com/docs/servers-location, where other regions can be requested.
    /// </summary>
    public static class ConvertApiServers
    {
        /// <summary>
        /// World wide, <c>v2.convertapi.com</c>: the default. Routes each request to the nearest data center.
        /// </summary>
        public static readonly Uri Global = new Uri("https://v2.convertapi.com");

        /// <summary>
        /// European Union, <c>eu-v2.convertapi.com</c>: Amsterdam (NL) and Frankfurt (DE). For customers whose files
        /// must stay in the EU (GDPR).
        /// </summary>
        public static readonly Uri Eu = new Uri("https://eu-v2.convertapi.com");

        /// <summary>
        /// United Kingdom, <c>uk-v2.convertapi.com</c>: London.
        /// </summary>
        public static readonly Uri Uk = new Uri("https://uk-v2.convertapi.com");

        /// <summary>
        /// United States, <c>us-v2.convertapi.com</c>: Washington DC and San Jose.
        /// </summary>
        public static readonly Uri Us = new Uri("https://us-v2.convertapi.com");

        /// <summary>
        /// Canada, <c>ca-v2.convertapi.com</c>: Toronto.
        /// </summary>
        public static readonly Uri Ca = new Uri("https://ca-v2.convertapi.com");

        /// <summary>
        /// Southeast Asia, <c>as-v2.convertapi.com</c>: Singapore.
        /// </summary>
        public static readonly Uri As = new Uri("https://as-v2.convertapi.com");

        /// <summary>
        /// Japan, <c>jp-v2.convertapi.com</c>: Tokyo.
        /// </summary>
        public static readonly Uri Jp = new Uri("https://jp-v2.convertapi.com");

        /// <summary>
        /// Australia, <c>au-v2.convertapi.com</c>: Sydney.
        /// </summary>
        public static readonly Uri Au = new Uri("https://au-v2.convertapi.com");
    }
}
