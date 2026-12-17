using Ork.Clients;
using Tide.Asgard.Core.Locking;
using Tide.Asgard.Core.mTLS;
using Tide.Asgard.Core.TokenExchange;

namespace Tide.Asgard.Core;

internal class AsgardService(
	TideClientManagerProvider tideClientManagerProvider,
	IAsgardCache asgardCache,
	ICallContextAccessor callContextAccessor,
	ITokenExchangeService tokenExchangeService,
	IHttpClientFactory httpClientFactory,
	AsgardSettings asgardSettings
	) : IAsgardService
{
	public ILockContext CreateLockContext(string? clientIdForContext = null)
	{
		var context = new LockContext(asgardCache, tideClientManagerProvider, callContextAccessor, tokenExchangeService, asgardSettings);
		if (clientIdForContext != null) context.ForClient(clientIdForContext);
		return context;
	}

	public HttpClient GetHttpClient(string resourceClientId)
	{
		// checked here, so a bad id fails now rather than in the middle of a TLS handshake
		if (!RealmCertificateValidation.IsCertifiableClientId(resourceClientId))
			throw new ArgumentException($"'{resourceClientId}' is not a client id the realm CA certifies", nameof(resourceClientId));
		return httpClientFactory.CreateClient($"{MTLSAsgardClientOptions.NAME_PREFIX}:{resourceClientId}");
	}
	public async Task<string> ExchangeContextTokenForApplicationToken(string? exchangeTargetClient = null)
	{
		var tokenId = callContextAccessor.GetRequiredCallContext().User.GetTokenCacheId(exchangeTargetClient);
		var token = await asgardCache.GetApplicationToken(tokenId);
		if (token == null)
		{
			var resp = await tokenExchangeService.ExchangeToken(asgardSettings.ClientName, exchangeTargetClient);
			token = resp.ApplicationAccessToken;
			await asgardCache.AddApplicationToken(tokenId, token, resp.ExpiresAt);
		}
		return token;
	}
	public AsgardSettings GetSettings() => asgardSettings;
}
