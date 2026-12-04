using System;
using Newtonsoft.Json;

namespace ConvertApiDotNet.Model
{
    public class ConvertApiFile
    {
        public string FileId { get; set; }        
        public string FileName { get; set; }        
        public string FileExt { get; set; }
        public int FileSize { get; set; }
        public Uri Url { get; set; }

        // The server that produced this result, set by ConvertAsync; null for a file built or deserialized elsewhere.
        [JsonIgnore]
        internal Uri ServerBaseUri { get; set; }

        // True when that server came from an instance's own settings (ConvertApiOptions), not the static ones.
        [JsonIgnore]
        internal bool ServerIsInstanceSetting { get; set; }
    }
}
