using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Web;

namespace Tide.Asgard.Tests.Support;

/// <summary>
/// Stands in for the far end of an http client: it keeps what was sent, and answers with whatever the test says.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
	public List<SentRequest> Requests { get; } = [];
	public Func<SentRequest, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

	public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
		var sent = new SentRequest(
			request.RequestUri!,
			request.Headers.Authorization?.ToString(),
			request.Headers.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase),
			HttpUtility.ParseQueryString(body));
		Requests.Add(sent);

		var response = Respond(sent);
		response.RequestMessage = request;
		return response;
	}
}

/// <param name="Form">The body read as a form. A field that was not sent is null.</param>
internal sealed record SentRequest(Uri Url, string? Authorization, Dictionary<string, string> Headers, NameValueCollection Form);
