using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Tide.Asgard.Core;
using Tide.Asgard.Core.Crypto.Ed25519;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// Reading the Tidecloak adaptor and this resource's own settings, and the key the token caches are kept under.
/// </summary>
public sealed class TidecloakAdapterTests
{
	private const string ED25519_KEY = "11qYAYKxCrfVS_7TyWQHOg7hcvPapiMlrwIaaPcHURo";

	[Fact]
	public void The_realms_signing_key_is_the_Ed25519_key_among_the_adaptors_keys()
	{
		var adaptor = Configuration(
			("Keycloak:jwk:keys:0:kty", "RSA"),
			("Keycloak:jwk:keys:1:kty", "OKP"),
			("Keycloak:jwk:keys:1:crv", "Ed25519"),
			("Keycloak:jwk:keys:1:x", ED25519_KEY)).GetSection("Keycloak");

		var key = Assert.IsType<EdDsaSecurityKey>(TidecloakAdapter.GetEd25519IssuerKey(adaptor));

		Assert.Equal(ED25519_KEY, Base64UrlEncoder.Encode(key.EdDsa.Parameters.X));
	}

	[Fact]
	public void An_adaptor_without_an_Ed25519_key_is_refused()
	{
		var withoutKeys = Configuration(("Keycloak:realm", "realm")).GetSection("Keycloak");
		var withOnlyAnRsaKey = Configuration(("Keycloak:jwk:keys:0:kty", "RSA")).GetSection("Keycloak");

		Assert.Throws<InvalidOperationException>(() => TidecloakAdapter.GetEd25519IssuerKey(withoutKeys));
		Assert.Throws<NotSupportedException>(() => TidecloakAdapter.GetEd25519IssuerKey(withOnlyAnRsaKey));
	}

	[Fact]
	public void The_resources_keys_are_kept_in_the_working_directory_unless_the_Asgard_section_says_where()
	{
		var configured = Configuration(("Asgard:identity_key_path", "/keys/resource.key"), ("Asgard:tide_key_path", "/keys/tide.key"));

		Assert.Equal(("./resource.key", "./tide.key"), TidecloakAdapter.GetResourceKeyPaths(Configuration()));
		Assert.Equal(("/keys/resource.key", "/keys/tide.key"), TidecloakAdapter.GetResourceKeyPaths(configured));
	}

	[Fact]
	public void An_exchanged_token_is_cached_under_the_token_it_was_exchanged_for_and_the_resource_it_is_for()
	{
		var user = Tokens.User("token-id", Tokens.DPOP_CONFIRMATION);
		var sameToken = Tokens.User("token-id", Tokens.DPOP_CONFIRMATION);
		var anotherToken = Tokens.User("another-token-id", Tokens.DPOP_CONFIRMATION);

		Assert.Equal(user.GetTokenCacheId(), sameToken.GetTokenCacheId());
		Assert.NotEqual(user.GetTokenCacheId(), anotherToken.GetTokenCacheId());
		Assert.NotEqual(user.GetTokenCacheId(), user.GetTokenCacheId("billing"));
		Assert.NotEqual(user.GetTokenCacheId("billing"), user.GetTokenCacheId("analytics"));

		// a token without an id cannot be told from any other, so it has no place in the cache
		Assert.Throws<InvalidOperationException>(() => new System.Security.Claims.ClaimsPrincipal().GetTokenCacheId());
	}

	private static IConfiguration Configuration(params (string Key, string Value)[] settings)
		=> new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value))).Build();
}
