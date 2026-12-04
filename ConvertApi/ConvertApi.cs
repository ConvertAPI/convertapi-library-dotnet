using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ConvertApiDotNet.Constants;
using ConvertApiDotNet.Exceptions;
using ConvertApiDotNet.Interface;
using ConvertApiDotNet.Model;
using Newtonsoft.Json;
using Microsoft.OpenApi.Readers;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Interfaces;

namespace ConvertApiDotNet
{
    public class ConvertApi
    {
        /// <summary>
        /// The name of the environment variable the SDK reads the API token from when no token is set in code.
        /// </summary>
        public const string TokenEnvironmentVariable = "CONVERTAPI_TOKEN";

        /// <summary>
        /// The API token set in code. When it is null or empty, the SDK reads the token from the
        /// <c>CONVERTAPI_TOKEN</c> environment variable at each request.
        /// </summary>
        public static string ApiToken;

        /// <summary>
        /// The server every instance without its own <see cref="ConvertApiOptions.BaseUri"/> sends requests to.
        /// To call different servers from one process, give each instance its own with
        /// <see cref="ConvertApi(ConvertApiOptions)"/>.
        /// </summary>
        public static string ApiBaseUri = "https://v2.convertapi.com";
        private static IConvertApiHttpClient _convertApiHttpClient;

        // An instance with no settings of its own: it reads the static ones at each request. File parameters created
        // without an instance upload through it.
        internal static readonly ConvertApi Shared = new ConvertApi();

        // Per-instance settings, set only by the ConvertApiOptions constructor. Null means "use the static one".
        private readonly Uri _baseUri;
        private readonly string _apiToken;
        private readonly IConvertApiHttpClient _httpClient;
        private readonly bool _hasOptions;

        // Where a user finds or gets a token. Tagged so the website can count the visits this message sends.
        private const string TokenUrl = "https://www.convertapi.com/a/signup?ReturnUrl=%2Fa%2Fauthentication&utm_source=dotnet-sdk&utm_medium=referral&utm_campaign=dotnet-sdk&utm_content=error-no-token";

        /// <summary>
        /// Initializes a new instance of the ConvertApi class that uses the token set in <see cref="ApiToken"/>, or
        /// else the token in the <c>CONVERTAPI_TOKEN</c> environment variable.
        /// </summary>
        public ConvertApi()
        {
        }

        /// <summary>
        /// Initializes a new instance of the ConvertApi class.
        /// </summary>
        /// <param name="apiToken">The API token. When it is null or empty, the token is read from the <c>CONVERTAPI_TOKEN</c>
        /// environment variable. Find your token at https://www.convertapi.com/a/authentication</param>
        /// <param name="convertApiHttpClient">The HTTP client for making API requests.</param>
        public ConvertApi(string apiToken, IConvertApiHttpClient convertApiHttpClient)
        {
            ApiToken = apiToken;
            _convertApiHttpClient = convertApiHttpClient;
        }

        /// <summary>
        /// Initializes a new instance of the ConvertApi class.
        /// </summary>
        /// <param name="apiToken">The API token. Find your token at https://www.convertapi.com/a/authentication.
        /// To read it from the <c>CONVERTAPI_TOKEN</c> environment variable instead, call <c>new ConvertApi()</c>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="apiToken"/> is null or empty.</exception>
        public ConvertApi(string apiToken)
        {
            if (string.IsNullOrEmpty(apiToken))
                throw new ArgumentNullException(nameof(apiToken),
                    "The API token is empty. Pass your token, or set the " + TokenEnvironmentVariable +
                    " environment variable and call new ConvertApi(). Find your token at " + TokenUrl);

            ApiToken = apiToken;
        }

        /// <summary>
        /// Initializes a new instance of the ConvertApi class with its own server, token and HTTP client, which
        /// leaves the static <see cref="ApiBaseUri"/>, <see cref="ApiToken"/> and shared client unchanged. Use it to
        /// call different servers or accounts from one process at the same time. To upload a file through this
        /// instance, pass it to the <see cref="ConvertApiFileParam"/> constructor, for example
        /// <c>new ConvertApiFileParam(convertApi, "file.docx")</c>.
        /// </summary>
        /// <param name="options">The settings. A setting left null falls back to the static one.</param>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        /// <exception cref="ArgumentException"><see cref="ConvertApiOptions.BaseUri"/> is not an absolute http or https URI.</exception>
        public ConvertApi(ConvertApiOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            var baseUri = options.BaseUri;
            if (baseUri != null && (!baseUri.IsAbsoluteUri ||
                                    (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)))
                throw new ArgumentException(
                    $"BaseUri must be an absolute http or https URI, such as {ConvertApiServers.Eu}. It was '{baseUri}'.",
                    nameof(options));

            // Copied, so changing the options object later does not change this instance.
            _baseUri = baseUri;
            _apiToken = string.IsNullOrEmpty(options.ApiToken) ? null : options.ApiToken;
            _httpClient = options.HttpClient;
            _hasOptions = true;
        }

        // True when this instance was created with ConvertApiOptions, even if every setting in them is null.
        internal bool HasOptions => _hasOptions;

        // A builder for a request URL on this instance's server: its own BaseUri, else the static ApiBaseUri read now.
        internal UriBuilder NewUriBuilder()
        {
            return _baseUri != null ? new UriBuilder(_baseUri) : new UriBuilder(ApiBaseUri);
        }

        // The client this instance sends requests with: its own, else the shared one.
        internal IConvertApiHttpClient Client => _httpClient ?? GetClient();

        // The token this instance sends: its own, else the static resolution. Throws before anything is sent when
        // there is none.
        internal string ResolveInstanceToken()
        {
            return _apiToken ?? ResolveToken();
        }

        // The token if one is set, or null. For requests that also work without a token.
        internal string FindInstanceToken()
        {
            return _apiToken ?? FindToken();
        }

        /// <summary>
        /// The token requests use: <see cref="ApiToken"/> if it is set, otherwise the <c>CONVERTAPI_TOKEN</c>
        /// environment variable. Throws before anything is sent when neither is set.
        /// </summary>
        internal static string ResolveToken()
        {
            var token = FindToken();
            if (token == null)
                throw new ConvertApiException(HttpStatusCode.Unauthorized, NoTokenMessage, NoTokenMessage);
            return token;
        }

        // The token if one is set, or null. For requests that also work without a token.
        internal static string FindToken()
        {
            if (!string.IsNullOrEmpty(ApiToken))
                return ApiToken;
            var fromEnvironment = Environment.GetEnvironmentVariable(TokenEnvironmentVariable)?.Trim();
            return string.IsNullOrEmpty(fromEnvironment) ? null : fromEnvironment;
        }

        private static readonly string NoTokenMessage =
            "No ConvertAPI token. Set the " + TokenEnvironmentVariable + " environment variable, or pass the token to " +
            "new ConvertApi(\"your-api-token\"). Nothing was uploaded. Find your token at " + TokenUrl;

        public static IConvertApiHttpClient GetClient()
        {
            return _convertApiHttpClient ?? (_convertApiHttpClient = new DefaultConvertApiHttpClient());
        }

        /// <summary>
        /// Convert files from one format to another, for example <c>ConvertAsync("docx", "pdf", new ConvertApiFileParam("file.docx"))</c>.
        /// Waits for the uploads of every <see cref="ConvertApiFileParam"/>, then converts.
        /// </summary>
        /// <param name="fromFormat">The source format, such as "docx", "html" or "pdf".</param>
        /// <param name="toFormat">The target format, such as "pdf", "jpg" or "docx".</param>
        /// <param name="parameters">The files and conversion options.</param>
        /// <returns>The result files, still on the server: save them with <c>SaveFilesAsync</c> or <c>SaveFileAsync</c>.</returns>
        /// <exception cref="ConvertApiException">The service answered with an error. 401: the token is missing or
        /// invalid. 403: no conversions left or the account is suspended.</exception>
        public async Task<ConvertApiResponse> ConvertAsync(string fromFormat, string toFormat, params ConvertApiBaseParam[] parameters)
        {
            return await ConvertAsync(fromFormat, toFormat, (IEnumerable<ConvertApiBaseParam>)parameters);
        }

        /// <inheritdoc cref="ConvertAsync(string, string, ConvertApiBaseParam[])"/>
        public async Task<ConvertApiResponse> ConvertAsync(string fromFormat, string toFormat, IEnumerable<ConvertApiBaseParam> parameters)
        {
            var token = ResolveInstanceToken();
            var content = new MultipartFormDataContent
            {
                { new StringContent("true"), "StoreFile" }                
            };

            var ignoredParameters = new[] { "StoreFile", "Async", "JobId" };


            var validParameters = parameters.Where(n => !ignoredParameters.Contains(n.Name, StringComparer.OrdinalIgnoreCase)).ToList();

            // The server this conversion goes to, read once: the check below and the conversion request both use it,
            // so a change to the static ApiBaseUri while the uploads are running cannot move the conversion.
            var serverBuilder = NewUriBuilder();
            var server = serverBuilder.Uri;

            // A file on another server is not on this one. Checked before waiting for any upload, and only when this
            // instance or the parameter has its own settings, so code that uses only the static settings behaves as
            // before.
            // The results inherit the protection: they are checked later if this instance has its own settings or
            // any input came from an instance, so a conversion in between cannot drop the restriction.
            var protectResults = HasOptions;
            foreach (var fileParameter in validParameters.OfType<ConvertApiFileParam>())
            {
                CheckServer(fileParameter.Name, fileParameter.ServerBaseUri, fileParameter.Owner != null, server,
                    "Create the parameter with this instance, for example new ConvertApiFileParam(convertApi, path).");
                protectResults |= fileParameter.Owner != null;
                // Earlier results and uploads: each file is on the server that produced it.
                foreach (var resultFile in fileParameter.ResultFiles)
                {
                    var isProtected = resultFile?.ServerIsInstanceSetting == true;
                    CheckServer(fileParameter.Name, resultFile?.ServerBaseUri, isProtected, server,
                        "Convert the file with the instance that produced it, or download it and upload it with this instance.");
                    protectResults |= isProtected;
                }
            }

            var dicList = new ParamDictionary();
            var uploadedInputs = new List<ConvertApiFile>();
            foreach (var parameter in validParameters)
            {
                if (parameter is ConvertApiParam)
                {
                    foreach (var value in (parameter as ConvertApiParam).GetValues())
                    {
                        dicList.Add(parameter.Name, value);
                    }
                }
                else if (parameter is ConvertApiFileParam)
                {
                    var convertApiUpload = await (parameter as ConvertApiFileParam).GetUploadedFileAsync();
                    if (convertApiUpload != null)
                    {
                        dicList.Add(parameter.Name, convertApiUpload);
                        uploadedInputs.Add(convertApiUpload);
                    }
                    else
                    {
                        foreach (var value in (parameter as ConvertApiFileParam).GetValues())
                        {
                            dicList.Add(parameter.Name, value);

                            // Track server-stored files referenced by URL so they can be deleted later
                            if (Uri.TryCreate(value, UriKind.Absolute, out var refUri))
                            {
                                try
                                {
                                    var apiHost = server.Host;
                                    if (string.Equals(refUri.Host, apiHost, StringComparison.OrdinalIgnoreCase))
                                    {
                                        uploadedInputs.Add(new ConvertApiFile { Url = refUri });
                                    }
                                }
                                catch
                                {
                                    // ignore malformed ApiBaseUri or any unexpected issues
                                }
                            }
                        }
                    }
                }
            }


            foreach (var s in dicList.Get())
            {
                switch (s.Value)
                {
                    case string value:
                        content.Add(new StringContent(value), s.Key);
                        break;
                    case ConvertApiFile upload:
                        content.Add(new StringContent(upload.FileId), s.Key);

                        //Set FROM format if it is not set
                        if (string.Equals(fromFormat.ToLower(), "*", StringComparison.OrdinalIgnoreCase))
                        {
                            fromFormat = upload.FileExt;
                        }

                        break;
                }
            }
            
            var url = serverBuilder;
            url.Path = $"convert/{fromFormat}/to/{toFormat}";

            TimeSpan? requestTimeOut = null;
            var timeoutParameter = dicList.Find("timeout");
            if (!string.IsNullOrEmpty(timeoutParameter) && int.TryParse(timeoutParameter, out var parsedTimeOut))
            {
                requestTimeOut = TimeSpan.FromSeconds(parsedTimeOut).Add(ConvertApiConstants.ConversionTimeoutDelta);
            }


            var response = await Client.PostAsync(url.Uri, requestTimeOut, content, token);
            var result = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != HttpStatusCode.OK)
                throw new ConvertApiException(response.StatusCode, ConvertApiException.MessageFor(response.StatusCode,
                    $"Conversion from {fromFormat} to {toFormat} error. {response.ReasonPhrase}"), result);
            var apiResponse = JsonConvert.DeserializeObject<ConvertApiResponse>(result);
            if (apiResponse != null)
            {
                // Remember where each result is, so converting it further on another server can be refused.
                foreach (var file in apiResponse.Files ?? new ConvertApiFile[0])
                {
                    if (file == null) continue;
                    file.ServerBaseUri = server;
                    file.ServerIsInstanceSetting = protectResults;
                }

                // Attach uploaded input files so DeleteFilesAsync(response) can remove them later
                apiResponse.UploadedInputFiles = uploadedInputs;
            }
            return apiResponse;
        }

        // Throws when a file is on a server other than the one this conversion goes to. Skipped when the server is
        // unknown, and when neither this instance nor the file's origin has its own settings, so code that uses only
        // the static settings behaves as before.
        private void CheckServer(string parameterName, Uri fileServer, bool fileServerIsInstanceSetting, Uri server, string advice)
        {
            if (fileServer == null || (!HasOptions && !fileServerIsInstanceSetting))
                return;
            if (Uri.Compare(fileServer, server, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped,
                    StringComparison.OrdinalIgnoreCase) != 0)
                throw new ArgumentException(
                    $"The file parameter '{parameterName}' is on {fileServer.GetLeftPart(UriPartial.Authority)}, but this " +
                    $"ConvertApi instance converts on {server.GetLeftPart(UriPartial.Authority)}. {advice}",
                    "parameters");
        }

        /// <summary>
        /// Retrieves strongly typed metadata about a specific converter by parsing the service OpenAPI schema.
        /// </summary>
        /// <param name="src">Source format, e.g. "docx" or "*".</param>
        /// <param name="dst">Destination format, e.g. "pdf".</param>
        /// <param name="ct">Cancellation token.</param>
        /// <returns>Returns converter metadata model to build dynamic forms/UI.</returns>
        [Obsolete("Use ConverterCatalog instead")]
        public async Task<Converter> GetConverterInfo(string src, string dst, System.Threading.CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(src)) throw new ArgumentNullException(nameof(src));
            if (string.IsNullOrWhiteSpace(dst)) throw new ArgumentNullException(nameof(dst));

            // Endpoint without leading "convert/" as used by the info/openapi endpoint
            var endpoint = $"{src.Trim('/')}/to/{dst.Trim('/')}".Trim('/');

            // Try endpoint-specific OpenAPI first, then fall back to root.
            var doc = await TryFetchOpenApiAsync($"info/openapi/{endpoint}", ct) ?? await TryFetchOpenApiAsync("info/openapi", ct);
            if (doc == null)
                throw new InvalidOperationException("OpenAPI document could not be retrieved.");

            var pathKey = $"/convert/{endpoint}";
            if (!doc.Paths.TryGetValue(pathKey, out var pathItem) || pathItem == null)
                throw new InvalidOperationException($"Converter path '{pathKey}' not found in OpenAPI document.");

            // Use POST operation
            if (pathItem.Operations == null || !pathItem.Operations.TryGetValue(Microsoft.OpenApi.Models.OperationType.Post, out var postOp))
                throw new InvalidOperationException("POST operation not defined for the converter in OpenAPI.");

            var model = new Converter
            {
                Title = string.IsNullOrWhiteSpace(pathItem.Summary) ? (postOp.Summary ?? pathKey) : pathItem.Summary,
                Summary = string.IsNullOrWhiteSpace(pathItem.Description) ? postOp.Description : pathItem.Description,
                AcceptsFormats = string.Empty,
                AcceptsMultiple = false,
                Parameters = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
            };

            // Collect accept formats from x-ca-source-formats extension (operation has priority)
            var accept = GetExtensionString(postOp.Extensions, "x-ca-source-formats") ?? GetExtensionString(pathItem.Extensions, "x-ca-source-formats");
            if (!string.IsNullOrWhiteSpace(accept))
            {
                var list = accept.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                 .Select(v => (v ?? string.Empty).Trim())
                                 .Where(v => !string.IsNullOrWhiteSpace(v))
                                 .Select(v => v.StartsWith(".") ? v : "." + v)
                                 .Distinct(StringComparer.OrdinalIgnoreCase)
                                 .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
                                 .ToList();
                model.AcceptsFormats = string.Join(",", list);
            }

            // Parse request body schema for parameters and multiple file support
            if (postOp.RequestBody?.Content != null)
            {
                foreach (var content in postOp.RequestBody.Content)
                {
                    var schema = content.Value?.Schema;
                    if (schema == null) continue;

                    if (schema.Properties != null)
                    {
                        foreach (var kvp in schema.Properties)
                        {
                            var name = kvp.Key;
                            var s = kvp.Value;

                            // Detect files support
                            var isBinary = string.Equals(s.Format, "binary", StringComparison.OrdinalIgnoreCase);
                            var isFilesArray = string.Equals(s.Type, "array", StringComparison.OrdinalIgnoreCase) && s.Items != null && string.Equals(s.Items.Format, "binary", StringComparison.OrdinalIgnoreCase);
                            if (isFilesArray && name.Equals("files", StringComparison.OrdinalIgnoreCase))
                                model.AcceptsMultiple = true;

                            // Skip file/binary parameters from the simple dictionary
                            if (isBinary || isFilesArray)
                                continue;

                            var label = GetExtensionString(s.Extensions, "x-ca-label") ?? name;
                            model.Parameters[name] = label;

                            // If accept list still empty, try property-level extension
                            if (string.IsNullOrWhiteSpace(model.AcceptsFormats))
                            {
                                var propAccept = GetExtensionString(s.Extensions, "x-ca-source-formats");
                                if (!string.IsNullOrWhiteSpace(propAccept))
                                {
                                    var list2 = propAccept.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                                          .Select(v => (v ?? string.Empty).Trim())
                                                          .Where(v => !string.IsNullOrWhiteSpace(v))
                                                          .Select(v => v.StartsWith(".") ? v : "." + v)
                                                          .Distinct(StringComparer.OrdinalIgnoreCase)
                                                          .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
                                                          .ToList();
                                    model.AcceptsFormats = string.Join(",", list2);
                                }
                            }
                        }
                    }
                }
            }

            // Fallbacks
            if (string.IsNullOrWhiteSpace(model.AcceptsFormats))
            {
                var from = (src ?? string.Empty).Trim().Trim('.');
                if (!string.IsNullOrWhiteSpace(from) && !string.Equals(from, "*", StringComparison.Ordinal))
                    model.AcceptsFormats = "." + from.ToLowerInvariant();
            }

            return model;
        }

        private async Task<Microsoft.OpenApi.Models.OpenApiDocument> TryFetchOpenApiAsync(string path, System.Threading.CancellationToken ct)
        {
            var url = NewUriBuilder();
            url.Path = path;
            try
            {
                var response = await Client.GetAsync(url.Uri, ConvertApiConstants.DownloadTimeout, FindInstanceToken());
                if (response.StatusCode != HttpStatusCode.OK)
                    return null;
                var json = await response.Content.ReadAsStringAsync();
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var reader = new OpenApiStreamReader();
                    var doc = reader.Read(ms, out var diagnostic);
                    return doc;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string GetExtensionString(System.Collections.Generic.IDictionary<string, IOpenApiExtension> extensions, string key)
        {
            if (extensions == null) return null;
            if (!extensions.TryGetValue(key, out var ext) || ext == null) return null;
            if (ext is OpenApiString s) return s.Value;
            if (ext is Microsoft.OpenApi.Any.OpenApiArray arr)
            {
                try
                {
                    var joined = string.Join(",", arr.Select(a => (a as OpenApiString)?.Value).Where(v => !string.IsNullOrWhiteSpace(v)));
                    return joined;
                }
                catch { return null; }
            }
            return null;
        }

        /// <summary>
        /// Get user/account information
        /// </summary>
        /// <returns>Returns account status like user name, credits left and other information</returns>
        public async Task<ConvertApiUser> GetUserAsync()
        {
            var token = ResolveInstanceToken();
            var url = NewUriBuilder();
            url.Path = "user";

            var response = await Client.GetAsync(url.Uri, ConvertApiConstants.DownloadTimeout, token);
            var result = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != HttpStatusCode.OK)
                throw new ConvertApiException(response.StatusCode,
                    ConvertApiException.MessageFor(response.StatusCode, $"Retrieve user information failed. {response.ReasonPhrase}"), result);
            return JsonConvert.DeserializeObject<ConvertApiUser>(result);
        }
    }
}