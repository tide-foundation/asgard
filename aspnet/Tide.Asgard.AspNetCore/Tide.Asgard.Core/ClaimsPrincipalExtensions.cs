using Cryptide.Tools;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Tide.Asgard.Core;

/// <summary>
/// Reads what Asgard needs from the claims of a validated access token.
/// </summary>
internal static class ClaimsPrincipalExtensions
{
	/// <summary>
	/// The token's id: its 'jti' claim.
	/// </summary>
	/// <exception cref="InvalidOperationException">The token has no 'jti' claim.</exception>
	public static string GetId(this ClaimsPrincipal principal)
	{
		if (principal.FindFirst("jti")?.Value is string jti && !string.IsNullOrWhiteSpace(jti))
			return jti;
		throw new InvalidOperationException("The ClaimsPrincipal does not contain a 'jti' claim.");
	}

	/// <summary>
	/// The key a token exchanged for this one is cached under: a hash of its id and, when the exchange was for another
	/// resource, of that resource - so tokens for different resources do not collide.
	/// </summary>
	/// <exception cref="InvalidOperationException">The token has no 'jti' claim.</exception>
	public static string GetTokenCacheId(this ClaimsPrincipal principal, string? exchangeTargetResource = null)
	{
		var jti = principal.GetId();
		var cacheKey = string.IsNullOrEmpty(exchangeTargetResource) ? jti : $"{jti}|{exchangeTargetResource}";
		return SHA256.HashData(cacheKey.FromUTF8ToByteArray()).ToBase64String();
	}
}
