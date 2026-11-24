using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Earshot.Core.Config;
using Earshot.Host.Infrastructure;

namespace Earshot.Host.Mcp;

/// <summary>Talks to the running host through its admin port, with the token of the data folder.</summary>
internal sealed class EarshotClient : IDisposable
{
    private const string NotRunning = "Earshot is not running. Start it from the Start menu.";

    private readonly AppPaths _paths;
    private readonly HttpClient _http;

    public EarshotClient(HostOptions options)
    {
        _paths = new AppPaths(options.DataDirectory);
        var port = options.AdminPort ?? new ConfigStore(_paths.Config).Read(c => c.Ports.Admin);
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task<JsonElement> GetAsync(string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task PostAsync(string path, object? body = null)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body ?? new { });
    }

    public void Dispose() => _http.Dispose();

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
    {
        // Read every time: the host may have been started, or set up again, after us.
        if (!File.Exists(_paths.AdminToken))
        {
            throw new InvalidOperationException(NotRunning);
        }
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await File.ReadAllTextAsync(_paths.AdminToken)).Trim());
        try
        {
            var response = await _http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? response
                : throw new InvalidOperationException($"Earshot answered {(int)response.StatusCode} to {path}");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException(NotRunning);
        }
    }
}
