namespace Tide.Asgard.Core;

/// <summary>
/// Carries Asgard's own headers across a call to another resource: the Asgard-* ones the call being served arrived with
/// go out with it, and an Asgard error the other resource answers with comes back as an <see cref="AsgardException"/>.
/// </summary>
internal class AsgardMessageHandler(ICallContextAccessor callContextAccessor) : DelegatingHandler
{
	protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		AddAsgardRequestHeaders(request);
		var response = base.Send(request, cancellationToken);
		ThrowIfAsgardError(response);
		return response;
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		AddAsgardRequestHeaders(request);
		var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
		ThrowIfAsgardError(response);
		return response;
	}

	private void AddAsgardRequestHeaders(HttpRequestMessage request)
	{
		var call = callContextAccessor.Current;
		if (call is null)
			return;

		foreach (var header in call.Headers)
		{
			if (!header.Key.StartsWith("Asgard-", StringComparison.OrdinalIgnoreCase))
				continue;

			if (request.Headers.Contains(header.Key))
				continue; // don't clobber a value the caller set explicitly

			request.Headers.TryAddWithoutValidation(header.Key, header.Value);
		}
	}

	private static void ThrowIfAsgardError(HttpResponseMessage response)
	{
		if (response.Headers.TryGetValues("Asgard-Exception", out var values) &&
			Enum.TryParse<AsgardErrorCode>(values.FirstOrDefault(), out var code))
		{
			throw new AsgardException(code, headers =>
			{
				foreach (var header in response.Headers)
				{
					if (header.Key.Equals("Asgard-Exception", StringComparison.OrdinalIgnoreCase))
						continue;

					if (header.Key.StartsWith("Asgard-", StringComparison.OrdinalIgnoreCase))
						headers[header.Key] = string.Join(",", header.Value);
				}
			});
		}
	}
}
