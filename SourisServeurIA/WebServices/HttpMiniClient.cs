using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Text;
using System.Threading.Tasks;

namespace SourisServeurIA.WebServices
{
    public static class HttpMiniClient
    {
        private static readonly HttpClient Client = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        public static async Task<string> GetRawStringAsync(string url, CancellationToken ct = default)
        {
            using HttpResponseMessage response = await Client.GetAsync(url, ct);
            response.EnsureSuccessStatusCode(); // Throws HttpRequestException on non-2xx status
            return await response.Content.ReadAsStringAsync(ct);
        }

        public static async Task<T?> GetJsonAsync<T>(string url, CancellationToken ct = default)
        {
            using HttpResponseMessage response = await Client.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
        }
    }
}
