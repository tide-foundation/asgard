using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Tide.Asgard.Core;

namespace Tide.Asgard.AspNetCore.Authentication;

/// <summary>
/// The call Asgard is serving, read from the http request: the access token from its Authorization header, and the
/// caller's approval from where <see cref="TokenExchange.RequireExchangeApproval"/> leaves it once it has checked it.
/// Nothing is copied - each value is read from the request when it is asked for, so it is there as soon as the
/// pipeline has produced it.
/// </summary>
internal sealed class HttpCallContext(HttpContext httpContext) : ICallContext
{
	/// <summary>The <see cref="HttpContext.Items"/> key the validated delegation proof is kept under.</summary>
	public const string DELEGATION_PROOF_ITEM = "ValidatedResourceDelegationProof";
	/// <summary>The <see cref="HttpContext.Items"/> key the validated Tide delegation signature is kept under.</summary>
	public const string TIDE_DELEGATION_SIGNATURE_ITEM = "ValidatedTideDelegationSignature";

	public ClaimsPrincipal User => httpContext.User;

	/// <summary>
	/// Read from the Authorization header, whose scheme says how the token is bound: a DPoP-bound token is sent under
	/// the DPoP scheme (RFC 9449), and a certificate-bound one as a Bearer token (RFC 8705).
	/// </summary>
	public AccessToken? AccessToken
	{
		get
		{
			var authorization = httpContext.Request.Headers.Authorization.ToString();
			if (authorization.StartsWith(DPOP_SCHEME, StringComparison.OrdinalIgnoreCase))
				return new AccessToken(authorization[DPOP_SCHEME.Length..].Trim(), TokenBinding.DPoP);
			if (authorization.StartsWith(BEARER_SCHEME, StringComparison.OrdinalIgnoreCase))
				return new AccessToken(authorization[BEARER_SCHEME.Length..].Trim(), TokenBinding.mTLS);
			return null;
		}
	}

	public string? DelegationProof => httpContext.Items.TryGetValue(DELEGATION_PROOF_ITEM, out var proof) ? proof as string : null;

	public string? TideDelegationSignature => httpContext.Items.TryGetValue(TIDE_DELEGATION_SIGNATURE_ITEM, out var signature) ? signature as string : null;

	public IEnumerable<KeyValuePair<string, IEnumerable<string?>>> Headers
		=> httpContext.Request.Headers.Select(header => KeyValuePair.Create<string, IEnumerable<string?>>(header.Key, header.Value));

	public IServiceProvider Services => httpContext.RequestServices;

	private const string DPOP_SCHEME = "DPoP ";
	private const string BEARER_SCHEME = "Bearer ";
}

/// <summary>
/// Under ASP.NET the call being served is the current http request.
/// </summary>
internal sealed class HttpCallContextAccessor(IHttpContextAccessor httpContextAccessor) : ICallContextAccessor
{
	public ICallContext? Current => httpContextAccessor.HttpContext is { } httpContext ? new HttpCallContext(httpContext) : null;
}
