using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Tide.Asgard.Core;
using Tide.Asgard.Core.TokenExchange;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// Exchanging the token a call was made with, when the call did not arrive over http.
/// </summary>
public sealed class TokenExchangeTests : IDisposable
{
	private readonly AsgardTestHost host = new();

	public void Dispose() => host.Dispose();

	[Fact]
	public async Task An_exchange_sends_the_calls_token_and_the_callers_approval()
	{
		var call = FakeCallContext.DPoP();

		await host.InCall(call, async services =>
		{
			var token = await services.GetRequiredService<IAsgardService>().ExchangeContextTokenForApplicationToken();

			var sent = Assert.Single(host.Tidecloak.Requests).Form;
			Assert.Equal("urn:ietf:params:oauth:grant-type:token-exchange", sent["grant_type"]);
			Assert.Equal(AsgardTestHost.CLIENT_ID, sent["client_id"]);
			Assert.Equal(call.AccessToken!.Value, sent["subject_token"]);
			Assert.Equal("delegation-proof", sent["actor_token"]);
			Assert.Equal("urn:ietf:params:oauth:token-type:delegation+jwt", sent["actor_token_type"]);
			Assert.Null(sent["audience"]);
			Assert.Null(sent["tide_delegation"]);

			Assert.Equal(AsgardTestHost.ExchangedToken(call.AccessToken.Value), token);
		});
	}

	[Fact]
	public async Task An_exchange_for_another_resource_names_it_and_a_Tide_secured_approval_brings_a_doken()
	{
		var call = FakeCallContext.DPoP(tideDelegationSignature: "tide-signature");

		await host.InCall(call, async services =>
		{
			var response = await services.GetRequiredService<ITokenExchangeService>().ExchangeToken(AsgardTestHost.CLIENT_ID, "billing");

			var sent = Assert.Single(host.Tidecloak.Requests).Form;
			Assert.Equal("billing", sent["audience"]);
			Assert.Equal("tide-signature", sent["tide_delegation"]);
			Assert.Equal("doken:billing", response.ApplicationDoken);

			// kept under the token and the resource it was exchanged for, so it never answers for another resource
			var cache = services.GetRequiredService<IAsgardCache>();
			Assert.Equal("doken:billing", await cache.GetApplicationTideDoken(call.User.GetTokenCacheId("billing")));
			Assert.Null(await cache.GetApplicationTideDoken(call.User.GetTokenCacheId()));
		});
	}

	[Fact]
	public async Task A_token_is_exchanged_once_for_each_resource()
	{
		var call = FakeCallContext.DPoP();

		await host.InCall(call, async services =>
		{
			var asgard = services.GetRequiredService<IAsgardService>();

			var first = await asgard.ExchangeContextTokenForApplicationToken();
			Assert.Equal(first, await asgard.ExchangeContextTokenForApplicationToken());
			Assert.Single(host.Tidecloak.Requests);

			Assert.NotEqual(first, await asgard.ExchangeContextTokenForApplicationToken("billing"));
			Assert.Equal(2, host.Tidecloak.Requests.Count);
		});

		// a later call with the same token brings no approval, and needs none: the exchange is already made
		await host.InCall(new FakeCallContext { User = call.User, AccessToken = call.AccessToken }, async services =>
		{
			await services.GetRequiredService<IAsgardService>().ExchangeContextTokenForApplicationToken();
			Assert.Equal(2, host.Tidecloak.Requests.Count);
		});
	}

	[Fact]
	public async Task A_call_without_the_callers_approval_is_asked_for_it()
	{
		await host.InCall(FakeCallContext.DPoP(delegationProof: null), async services =>
		{
			var exception = await Assert.ThrowsAsync<AsgardException>(() => services.GetRequiredService<ITokenExchangeService>().ExchangeToken());
			Assert.Equal(AsgardErrorCode.DelegationProofNotFound, exception.Code);
		});

		Assert.Empty(host.Tidecloak.Requests);
	}

	[Fact]
	public Task A_call_that_is_not_authenticated_is_refused() => AssertRefused(new FakeCallContext
	{
		User = new(new ClaimsIdentity([new Claim("jti", Guid.NewGuid().ToString()), new Claim("cnf", Tokens.DPOP_CONFIRMATION)])),
		AccessToken = new(Tokens.Jwt("unauthenticated"), TokenBinding.DPoP),
		DelegationProof = "delegation-proof"
	});

	[Fact]
	public Task A_call_without_an_access_token_is_refused() => AssertRefused(new FakeCallContext
	{
		User = Tokens.User(Guid.NewGuid().ToString(), Tokens.DPOP_CONFIRMATION),
		DelegationProof = "delegation-proof"
	});

	[Fact]
	public Task A_DPoP_token_that_is_not_bound_to_a_key_is_refused() => AssertRefused(new FakeCallContext
	{
		User = Tokens.User(Guid.NewGuid().ToString(), Tokens.CERTIFICATE_CONFIRMATION),
		AccessToken = new(Tokens.Jwt("sent-as-dpop"), TokenBinding.DPoP),
		DelegationProof = "delegation-proof"
	});

	[Fact]
	public Task An_mTLS_token_that_is_not_bound_to_a_certificate_is_refused() => AssertRefused(new FakeCallContext
	{
		User = Tokens.User(Guid.NewGuid().ToString(), Tokens.DPOP_CONFIRMATION),
		AccessToken = new(Tokens.Jwt("sent-as-bearer"), TokenBinding.mTLS),
		DelegationProof = "delegation-proof"
	});

	[Fact]
	public async Task Asgard_cannot_act_for_a_caller_outside_a_call()
	{
		using var scope = host.Services.CreateScope();

		await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IAsgardService>().ExchangeContextTokenForApplicationToken());
		Assert.Empty(host.Tidecloak.Requests);
	}

	/// <summary>The exchange is refused as a mistake in how Asgard is used, before anything is sent to Tidecloak.</summary>
	private async Task AssertRefused(FakeCallContext call)
	{
		await host.InCall(call, services => Assert.ThrowsAsync<InvalidOperationException>(() => services.GetRequiredService<ITokenExchangeService>().ExchangeToken()));

		Assert.Empty(host.Tidecloak.Requests);
	}
}
