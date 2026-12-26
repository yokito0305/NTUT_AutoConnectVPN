using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AutoVPN
{
    internal static class ReleaseCheck
    {
        private const string Repository = "yokito0305/NTUT_AutoConnectVPN";
        private const string Endpoint = "https://api.github.com/repos/" + Repository + "/releases/latest";
        internal const string ReleasePage = "https://github.com/" + Repository + "/releases/latest";
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 };

        [DataContract]
        private sealed class Release
        {
            [DataMember(Name = "tag_name", IsRequired = true)] public string Tag { get; set; }
            [DataMember(Name = "draft", IsRequired = true)] public bool Draft { get; set; }
            [DataMember(Name = "prerelease", IsRequired = true)] public bool Prerelease { get; set; }
        }

        internal static Version Parse(Stream body)
        {
            var release = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(body);
            if (release == null || release.Draft || release.Prerelease || String.IsNullOrEmpty(release.Tag))
                throw new InvalidDataException();
            var match = Regex.Match(release.Tag, @"\A[vV]?([0-9]+\.[0-9]+\.[0-9]+)\z");
            Version version;
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version))
                throw new InvalidDataException();
            return version;
        }

        internal static async Task<Version> LatestAsync(CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, Endpoint))
            {
                request.Headers.UserAgent.ParseAdd("NTUT-AutoVPN/" + AppVersion.Label);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                using (var response = await Client.SendAsync(request, token).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                        throw new RateLimitException();
                    response.EnsureSuccessStatusCode();
                    using (var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        return Parse(body);
                }
            }
        }
    }

    internal sealed class RateLimitException : Exception { }
}
