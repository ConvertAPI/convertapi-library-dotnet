using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using ConvertApiDotNet.Constants;
using ConvertApiDotNet.Exceptions;
using ConvertApiDotNet.Model;
using Newtonsoft.Json;

namespace ConvertApiDotNet
{
    public class ConvertApiBaseParam
    {
        public ConvertApiBaseParam(string name, string value)
        {
            Name = name;
            Value = new[] { value };
        }


        public ConvertApiBaseParam(string name, string[] values)
        {
            Name = name;
            Value = values;
        }

        public ConvertApiBaseParam(string name, Uri url)
        {
            Name = name;
            Value = new[] { url.ToString() };
        }

        /*protected ConvertApiBaseParam(string name, ConvertApiResponse convertApiResponse)
        {
            Name = name;
            Value = convertApiResponse.Files.Select(s => s.Url.ToString()).ToArray();
        }*/

        protected ConvertApiBaseParam(string name)
        {
            Name = name;
        }

        public string Name { get; }
        internal string[] Value;

        public IEnumerable<string> GetValues()
        {
            return Value;
        }
    }

    public class ConvertApiParam : ConvertApiBaseParam
    {
        public ConvertApiParam(string name, string value) : base(name, value)
        {
        }

        public ConvertApiParam(string name, int value) : this(name, value.ToString())
        {
        }

        public ConvertApiParam(string name, decimal value) : this(name, value.ToString(CultureInfo.InvariantCulture))
        {
        }
    }

    /// <summary>
    /// A file to convert: a local path, a <see cref="FileInfo"/>, a stream, a remote URL, an uploaded FileId, or
    /// the result of an earlier conversion. Local files, streams and URLs start uploading as soon as the parameter
    /// is created; <c>ConvertAsync</c> waits for them. They upload to the static <see cref="ConvertApi.ApiBaseUri"/>
    /// with the static token, unless the constructor is given a <see cref="ConvertApi"/> instance: then they upload
    /// with that instance's server, token and HTTP client (see <see cref="ConvertApiOptions"/>).
    /// </summary>
    public class ConvertApiFileParam : ConvertApiBaseParam
    {
        private Task<ConvertApiFile> Tasks { get; set; }

        // The instance this parameter was created with, or null for the static settings.
        internal ConvertApi Owner { get; private set; }

        // The server the file is on: where the upload went, or for a FileId given with an instance, that instance's
        // server. Null when unknown (a FileId given without an instance) and for result files, which carry their own.
        internal Uri ServerBaseUri { get; private set; }

        // The earlier results this parameter converts, each with the server that produced it; empty otherwise.
        internal ConvertApiFile[] ResultFiles { get; private set; } = new ConvertApiFile[0];

        /// <summary>
        /// Convert remote file.
        /// </summary>
        /// <param name="url">Remote file url</param>
        public ConvertApiFileParam(Uri url) : this("file", url)
        {
        }

        /// <summary>
        /// Convert a remote file, passed to the service under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(string name, Uri url) : base(name)
        {
            Tasks = Upload(StartUpload(null), url);
        }

        /// <summary>
        /// Convert a remote file, uploaded with the server, token and HTTP client of <paramref name="convertApi"/>.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, Uri url) : this(convertApi, "file", url)
        {
        }

        /// <summary>
        /// Convert a remote file, uploaded with the server, token and HTTP client of <paramref name="convertApi"/> and
        /// passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, string name, Uri url) : base(name)
        {
            Tasks = Upload(StartUpload(RequireInstance(convertApi)), url);
        }

        /// <summary>
        /// Convert a local file or reference an already uploaded file by its FileId.
        /// </summary>
        /// <param name="path">Path to a local file or a 32-character lowercase FileId.</param>
        public ConvertApiFileParam(string path) : this("file", path)
        {
        }

        /// <summary>
        /// Convert a local file or an uploaded FileId, passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(string name, string path) : base(name)
        {
            InitFromPath(null, path);
        }

        /// <summary>
        /// Convert a local file, uploaded with the server, token and HTTP client of <paramref name="convertApi"/>, or
        /// reference a file already uploaded to that server by its FileId.
        /// </summary>
        /// <param name="convertApi">The instance to upload with.</param>
        /// <param name="path">Path to a local file or a 32-character lowercase FileId.</param>
        public ConvertApiFileParam(ConvertApi convertApi, string path) : this(convertApi, "file", path)
        {
        }

        /// <summary>
        /// Convert a local file or an uploaded FileId with <paramref name="convertApi"/>, passed under the parameter
        /// name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, string name, string path) : base(name)
        {
            InitFromPath(RequireInstance(convertApi), path);
        }

        private void InitFromPath(ConvertApi convertApi, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException(
                    "Value must be a non-empty local file path or a 32-character lowercase FileId.",
                    nameof(path));

            // Prefer an existing local file path
            if (File.Exists(path))
            {
                Tasks = Upload(StartUpload(convertApi), new FileInfo(path));
                return;
            }

            // If it looks like a FileId, pass it as-is (no upload)
            if (LooksLikeFileId(path))
            {
                // Uploaded earlier, through this instance's server when one is given: remember it, upload nothing.
                if (convertApi != null)
                {
                    Owner = convertApi;
                    ServerBaseUri = convertApi.NewUriBuilder().Uri;
                }
                Value = new[] { path };
                return;
            }

            // Neither a file on disk nor a valid FileId
            throw new FileNotFoundException(
                $"Value '{path}' is neither an existing local file nor a valid FileId (32 lowercase alphanumeric characters).",
                path);
        }

        /// <summary>
        /// Convert local file.
        /// </summary>
        /// <param name="file">Full path to local file</param>
        public ConvertApiFileParam(FileInfo file) : this("File", file)
        {
        }

        /// <summary>
        /// Convert a local file, passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(string name, FileInfo file) : base(name)
        {
            Tasks = Upload(StartUpload(null), file);
        }

        /// <summary>
        /// Convert a local file, uploaded with the server, token and HTTP client of <paramref name="convertApi"/>.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, FileInfo file) : this(convertApi, "File", file)
        {
        }

        /// <summary>
        /// Convert a local file, uploaded with the server, token and HTTP client of <paramref name="convertApi"/> and
        /// passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, string name, FileInfo file) : base(name)
        {
            Tasks = Upload(StartUpload(RequireInstance(convertApi)), file);
        }

        /// <summary>
        /// Convert file from stream
        /// </summary>
        /// <param name="fileStream">File stream</param>
        /// <param name="fileName">Set source file name.</param>
        public ConvertApiFileParam(Stream fileStream, string fileName) : this("File", fileStream, fileName)
        {
        }

        /// <summary>
        /// Convert a stream, passed under the parameter name <paramref name="name"/>. The stream is disposed after the upload.
        /// </summary>
        public ConvertApiFileParam(string name, Stream fileStream, string fileName) : base(name)
        {
            Tasks = Upload(StartUpload(null), fileStream, fileName);
        }

        /// <summary>
        /// Convert a stream, uploaded with the server, token and HTTP client of <paramref name="convertApi"/>. The
        /// stream is disposed after the upload.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, Stream fileStream, string fileName) : this(convertApi, "File", fileStream, fileName)
        {
        }

        /// <summary>
        /// Convert a stream, uploaded with the server, token and HTTP client of <paramref name="convertApi"/> and
        /// passed under the parameter name <paramref name="name"/>. The stream is disposed after the upload.
        /// </summary>
        public ConvertApiFileParam(ConvertApi convertApi, string name, Stream fileStream, string fileName) : base(name)
        {
            Tasks = Upload(StartUpload(RequireInstance(convertApi)), fileStream, fileName);
        }

        /// <summary>
        /// Convert a result file of an earlier conversion, without downloading it.
        /// </summary>
        public ConvertApiFileParam(ConvertApiFile processedFile) : this("File", processedFile)
        {
        }

        /// <summary>
        /// Convert a result file of an earlier conversion, passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(string name, ConvertApiFile processedFile) : base(name, processedFile.Url)
        {
            ResultFiles = new[] { processedFile };
        }

        /// <summary>
        /// Convert every result file of an earlier conversion, without downloading them.
        /// </summary>
        public ConvertApiFileParam(ConvertApiResponse response) : this("File", response)
        {
        }

        /// <summary>
        /// Convert every result file of an earlier conversion, passed under the parameter name <paramref name="name"/>.
        /// </summary>
        public ConvertApiFileParam(string name, ConvertApiResponse response) : base(name)
        {
            Value = response.Files.Select(s => s.Url.ToString()).ToArray();
            ResultFiles = response.Files.ToArray();
        }

        private static ConvertApi RequireInstance(ConvertApi convertApi)
        {
            return convertApi ?? throw new ArgumentNullException(nameof(convertApi));
        }

        // Records who uploads and where, and returns the instance to upload with (the given one, or for null the
        // shared one that reads the static settings, as uploads always did) and the server, read once: the upload
        // goes to exactly the server recorded here.
        private (ConvertApi Uploader, Uri Server) StartUpload(ConvertApi convertApi)
        {
            Owner = convertApi;
            var uploader = convertApi ?? ConvertApi.Shared;
            try
            {
                ServerBaseUri = uploader.NewUriBuilder().Uri;
            }
            catch (Exception)
            {
                // A missing or malformed static ApiBaseUri fails the upload itself, as before: Upload reads it again
                // and throws inside the returned task.
            }
            return (uploader, ServerBaseUri);
        }

        private static UriBuilder UploadUrl((ConvertApi Uploader, Uri Server) target)
        {
            var url = target.Server != null ? new UriBuilder(target.Server) : target.Uploader.NewUriBuilder();
            url.Path = "/upload";
            return url;
        }

        private static async Task<ConvertApiFile> Upload((ConvertApi Uploader, Uri Server) target, FileInfo file)
        {
            using (var fileStream = file.OpenRead())
            {
                return await Upload(target, fileStream, fileStream.Name);
            }
        }

        // The uploaded file, marked with the server it is on, so reusing it elsewhere (new ConvertApiFileParam(uploaded))
        // is checked like a result. It is protected when it was uploaded with an instance rather than the static settings.
        private static ConvertApiFile Stamped(string json, UriBuilder url, ConvertApi uploader)
        {
            var file = JsonConvert.DeserializeObject<ConvertApiFile>(json);
            if (file != null)
            {
                file.ServerBaseUri = new Uri(url.Uri.GetLeftPart(UriPartial.Authority));
                file.ServerIsInstanceSetting = !ReferenceEquals(uploader, ConvertApi.Shared);
            }
            return file;
        }

        private static async Task<ConvertApiFile> Upload((ConvertApi Uploader, Uri Server) target, Stream fileStream, string fileName)
        {
            var convertApi = target.Uploader;
            HttpResponseMessage responseMessage;
            UriBuilder url;
            using (var content = new StreamContent(fileStream))
            {
                // Inside the using, so a missing token still disposes the stream, as a failed upload always did.
                var token = convertApi.ResolveInstanceToken();
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileNameStar = Path.GetFileName(fileName)
                };

                url = UploadUrl(target);

                responseMessage = await convertApi.Client.PostAsync(url.Uri, ConvertApiConstants.UploadTimeout, content, token);
            }

            var result = await responseMessage.Content.ReadAsStringAsync();
            if (responseMessage.StatusCode != HttpStatusCode.OK)
            {
                throw new ConvertApiException(responseMessage.StatusCode,
                    ConvertApiException.MessageFor(responseMessage.StatusCode, $"Unable to upload file. {responseMessage.ReasonPhrase}"), result);
            }

            return Stamped(result, url, convertApi);
        }

        private static async Task<ConvertApiFile> Upload((ConvertApi Uploader, Uri Server) target, Uri remoteFileUrl)
        {
            var convertApi = target.Uploader;
            var token = convertApi.ResolveInstanceToken();
            var url = UploadUrl(target);
            url.Query = $"url={WebUtility.UrlEncode(remoteFileUrl.ToString())}";

            var responseMessage = await convertApi.Client.PostAsync(url.Uri, ConvertApiConstants.UploadTimeout, null, token);
            var result = await responseMessage.Content.ReadAsStringAsync();
            if (responseMessage.StatusCode != HttpStatusCode.OK)
            {
                throw new ConvertApiException(responseMessage.StatusCode,
                    ConvertApiException.MessageFor(responseMessage.StatusCode, $"Unable to upload file. {responseMessage.ReasonPhrase}"), result);
            }

            return Stamped(result, url, convertApi);
        }

        /// <summary>
        /// Gets the uploaded file information if this instance initiated an upload.
        /// Returns null when this parameter was constructed from existing values (e.g., URL or response).
        /// </summary>
        public async Task<ConvertApiFile> GetUploadedFileAsync()
        {
            return Tasks == null ? null : await Tasks;
        }

        [Obsolete("Use GetUploadedFileAsync() instead.")]
        public async Task<ConvertApiFile> GetValueAsync()
        {
            return await GetUploadedFileAsync();
        }

        private static bool LooksLikeFileId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 32)
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                var isDigit = ch >= '0' && ch <= '9';
                var isLower = ch >= 'a' && ch <= 'z';
                if (!isDigit && !isLower)
                    return false;
            }

            return true;
        }
    }
}