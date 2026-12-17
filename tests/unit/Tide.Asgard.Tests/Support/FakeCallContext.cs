using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text.Json;
using Tide.Asgard.Core;

namespace Tide.Asgard.Tests.Support;

/// <summary>
/// A call that did not arrive over http. Each one made by <see cref="DPoP"/> or <see cref="MTLS"/> has a token id of
/// its own, because Asgard's caches are shared by everything in the process.
/// </summary>
internal sealed class FakeCallContext : ICallContext
{
	public ClaimsPrincipal User { get; init; } = new(new ClaimsIdentity());
	public AccessToken? AccessToken { get; init; }
	public string? DelegationProof { get; init; }
	public string? TideDelegationSignature { get; init; }
	public Dictionary<string, string> ArrivedWith { get; init; } = [];
	public IServiceProvider Services { get; set; } = null!;

	public IEnumerable<KeyValuePair<string, IEnumerable<string?>>> Headers
		=> ArrivedWith.Select(header => KeyValuePair.Create<string, IEnumerable<string?>>(header.Key, [header.Value]));

	/// <summary>A call from a browser: a DPoP-bound token, and by default the caller's approval.</summary>
	public static FakeCallContext DPoP(string? delegationProof = "delegation-proof", string? tideDelegationSignature = null)
	{
		var jti = Guid.NewGuid().ToString();
		return new()
		{
			User = Tokens.User(jti, Tokens.DPOP_CONFIRMATION),
			AccessToken = new(Tokens.Jwt($"user-{jti}"), TokenBinding.DPoP),
			DelegationProof = delegationProof,
			TideDelegationSignature = tideDelegationSignature
		};
	}

	/// <summary>A call from another resource: a certificate-bound token, and by default the caller's approval.</summary>
	public static FakeCallContext MTLS(string? delegationProof = "delegation-proof")
	{
		var jti = Guid.NewGuid().ToString();
		return new()
		{
			User = Tokens.User(jti, Tokens.CERTIFICATE_CONFIRMATION),
			AccessToken = new(Tokens.Jwt($"user-{jti}"), TokenBinding.mTLS),
			DelegationProof = delegationProof
		};
	}
}

/// <summary>
/// Holds the call a test is serving. It flows with the test's own execution, so tests that run side by side each see
/// their own.
/// </summary>
internal sealed class TestCallContextAccessor : ICallContextAccessor
{
	private readonly AsyncLocal<ICallContext?> current = new();

	public ICallContext? Current
	{
		get => current.Value;
		set => current.Value = value;
	}
}

internal static class Tokens
{
	public const string DPOP_CONFIRMATION = """{"jkt":"thumbprint"}""";
	public const string CERTIFICATE_CONFIRMATION = """{"x5t#S256":"thumbprint"}""";

	/// <summary>The claims of a validated access token with this id, bound the way <paramref name="cnf"/> says.</summary>
	public static ClaimsPrincipal User(string jti, string? cnf)
	{
		List<Claim> claims = [new("jti", jti)];
		if (cnf != null) claims.Add(new("cnf", cnf));
		return new(new ClaimsIdentity(claims, authenticationType: "test"));
	}

	/// <summary>Something with the shape of a JWT and this id. Nothing in these tests checks its signature.</summary>
	public static string Jwt(string jti)
		=> $"{Base64UrlEncoder.Encode("""{"alg":"none"}""")}.{Base64UrlEncoder.Encode(JsonSerializer.Serialize(new { jti }))}.signature";

	public static JsonElement HeaderOf(string jwt) => Decode(jwt.Split('.')[0]);

	public static JsonElement PayloadOf(string jwt) => Decode(jwt.Split('.')[1]);

	private static JsonElement Decode(string part) => JsonDocument.Parse(Base64UrlEncoder.Decode(part)).RootElement;
}
