using System;
using System.Net;
using System.Net.Http;
using System.Text;

namespace TarkovOverlay
{
    // One shared client for tarkov.dev. All methods block, so call them from background threads only.
    internal static class Http
    {
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            HttpClient client = new HttpClient(new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxConnectionsPerServer = 12,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            });
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TarkovFleaOverlay/3.0");
            return client;
        }

        public static byte[] GetBytes(string url)
        {
            return Client.GetByteArrayAsync(url).ConfigureAwait(false).GetAwaiter().GetResult();
        }

        public static string GetText(string url)
        {
            return Encoding.UTF8.GetString(GetBytes(url));
        }

        // Returns null with notModified = true when the server still has the version named by etag
        public static string GetTextIfChanged(string url, string etag, out string newEtag, out bool notModified)
        {
            newEtag = etag;
            notModified = false;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
                using (HttpResponseMessage resp = Client.SendAsync(req).ConfigureAwait(false).GetAwaiter().GetResult())
                {
                    if (resp.StatusCode == HttpStatusCode.NotModified)
                    {
                        notModified = true;
                        return null;
                    }
                    resp.EnsureSuccessStatusCode();
                    if (resp.Headers.ETag != null) newEtag = resp.Headers.ETag.ToString();
                    return Encoding.UTF8.GetString(resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false).GetAwaiter().GetResult());
                }
            }
        }
    }
}
