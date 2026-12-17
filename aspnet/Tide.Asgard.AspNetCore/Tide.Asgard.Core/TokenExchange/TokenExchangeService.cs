using System.Security.Claims;
using System.Text.Json;

namespace Tide.Asgard.Core.TokenExchange;

internal record TokenExchangeOptions(string subjectToken, string? scope = null, string? audience = null);
public interface ITokenExchangeService
{
	Task<TokenExchangeResponse> ExchangeToken();
	Task<TokenExchangeResponse> ExchangeToken(string requestingClientId, string? requestedAudience = null);
	//Task<TokenExchangeResponse> ExchangeToken(TokenExchangeOptions options);
}
public record TokenExchangeResponse(string ApplicationAccessToken, string? ApplicationDoken, DateTime ExpiresAt);
/// <summary>
/// Exchanges the access token a call was made with for one this resource acts for the caller with. Tidecloak only
/// makes the exchange when the caller approved it, so the call has to carry their delegation proof.
/// </summary>
internal class TokenExchangeService(IHttpClientFactory factory, ICallContextAccessor callContextAccessor, AsgardSettings asgardSettings, IAsgardCache cache) : ITokenExchangeService
{
	public Task<TokenExchangeResponse> ExchangeToken() => ExchangeToken(asgardSettings.ClientName);

	public async Task<TokenExchangeResponse> ExchangeToken(string requestingClientId, string? requestedAudience = null)
	{
		var call = callContextAccessor.GetRequiredCallContext();
		if (call.User.Identity?.IsAuthenticated != true)
		{
			throw new InvalidOperationException($"{nameof(TokenExchangeService)} can only be used in authenticated contexts.");
		}

		var subjectToken = call.AccessToken ?? throw new InvalidOperationException("The call has no access token to exchange. It has to be sent as either a DPoP or a Bearer token.");

		// ensure the token has the cnf claim of its binding, IN CASE this service was called without that binding being checked
		switch (subjectToken.Binding)
		{
			case TokenBinding.DPoP when !HasConfirmation(call.User, "jkt"):
				throw new InvalidOperationException("DPoP token must contain cnf.jkt claim for token exchange.");
			case TokenBinding.mTLS when !HasConfirmation(call.User, "x5t#S256"):
				throw new InvalidOperationException("Bearer token must contain cnf.x5t#S256 claim for token exchange.");
		}

		var delegationProof = call.DelegationProof ?? throw new AsgardException(AsgardErrorCode.DelegationProofNotFound);

		var forms = new Dictionary<string, string>
		{
			["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
			["client_id"] = requestingClientId,
			["subject_token"] = subjectToken.Value,
			["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
			["actor_token"] = delegationProof,
			["actor_token_type"] = "urn:ietf:params:oauth:token-type:delegation+jwt"
		};
		if (call.TideDelegationSignature is { } tideDelegationSignature) forms["tide_delegation"] = tideDelegationSignature;
		if (requestedAudience != null) forms["audience"] = requestedAudience;

		return await ExecuteExchange(call, new FormUrlEncodedContent(forms), requestedAudience);
	}

	// cnf arrives as a single JSON claim, e.g. {"jkt":"...","kc-jkt-type":"DPoP"}
	private static bool HasConfirmation(ClaimsPrincipal user, string thumbprintName)
	{
		var cnf = user.FindFirst("cnf")?.Value;
		if (string.IsNullOrEmpty(cnf)) return false;
		try
		{
			using var document = JsonDocument.Parse(cnf);
			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty(thumbprintName, out var thumbprint)
				&& thumbprint.ValueKind == JsonValueKind.String
				&& !string.IsNullOrEmpty(thumbprint.GetString());
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private async Task<TokenExchangeResponse> ExecuteExchange(ICallContext call, FormUrlEncodedContent content, string? requestedAudience)
	{
		var client = factory.CreateClient("Tidecloak");

		var resp = await client.PostAsync(
			$"protocol/openid-connect/token", content);

		if (!resp.IsSuccessStatusCode)
		{
			var error = await resp.Content.ReadAsStringAsync();
			throw new HttpRequestException(
				$"Token exchange failed: {resp.StatusCode} - {error}");
		}

		var json = await resp.Content.ReadAsStringAsync();
		var result = JsonDocument.Parse(json).RootElement;

		if (!result.TryGetProperty("access_token", out var token))
			throw new InvalidOperationException("Token exchange response did not contain an access_token.");

		string accessToken = token.GetString() ?? throw new InvalidOperationException("Token exchange response contained a null access_token.");

		if (!result.TryGetProperty("expires_in", out var expiresIn))
			throw new InvalidOperationException("Token exchange response did not contain an expires_in.");

		var expiresAt = DateTime.UtcNow.AddSeconds(expiresIn.GetInt32());

		// add tokens to cache
		var tokenId = call.User.GetTokenCacheId(requestedAudience);

		await cache.AddApplicationToken(tokenId, accessToken, expiresAt);

		string? applicationDoken = null;
		if (result.TryGetProperty("doken", out var doken))
		{
			// add doken to cache
			applicationDoken = doken.GetString()!;
			await cache.AddApplicationTideDoken(tokenId, applicationDoken, expiresAt);
		}

		return new TokenExchangeResponse(accessToken, applicationDoken, expiresAt);
	}
}