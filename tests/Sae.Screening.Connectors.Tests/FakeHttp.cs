using System.Net;
using System.Text;

namespace Sae.Screening.Connectors.Tests;

/// <summary>Records every request and answers from a function, so tests see exactly what goes over the wire.</summary>
public sealed class FakeHttp(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Calls.Add((request, body));
        return respond(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public HttpClient Client() => new(this);
}

public sealed class DictSecrets(Dictionary<string, string> values) : Sae.Screening.Core.Config.ISecrets
{
    public string? TryGet(string name) => values.GetValueOrDefault(name);
    public string Get(string name) => TryGet(name) ?? throw new InvalidOperationException(name);
}
