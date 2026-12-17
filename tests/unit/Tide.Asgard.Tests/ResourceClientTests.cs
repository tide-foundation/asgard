using Cryptide.Key;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Tide.Asgard.Core;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// The http client <see cref="IAsgardService.GetHttpClient"/> gives for calling another resource. Its handlers outlive
/// the call they are sending for, so everything they know about that call comes through the call context.
/// </summary>
public sealed class ResourceClientTests : IDisposable
{
	private readonly AsgardTestHost host = new();

	public void Dispose() => host.Dispose();

	[Fact]
	public async Task The_client_sends_the_token_exchanged_for_the_resource_it_calls()
	{
		var call = FakeCallContext.DPoP();
		call.ArrivedWith["Asgard-Trace"] = "trace-1";
		call.ArrivedWith["X-Other"] = "stays behind";

		await host.InCall(call, async services =>
		{
			var response = await services.GetRequiredService<IAsgardService>().GetHttpClient("analytics").GetAsync("https://analytics.test/api/summary");

			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			Assert.Equal("analytics", Assert.Single(host.Tidecloak.Requests).Form["audience"]);

			var sent = Assert.Single(host.OtherResource.Requests);
			Assert.Equal($"Bearer {AsgardTestHost.ExchangedToken(call.AccessToken!.Value, "analytics")}", sent.Authorization);

			// Asgard's own headers travel on with the call, and nothing else it arrived with does
			Assert.Equal("trace-1", sent.Headers["Asgard-Trace"]);
			Assert.DoesNotContain("X-Other", sent.Headers.Keys);
		});
	}

	[Fact]
	public async Task The_client_answers_a_delegation_challenge_and_sends_the_request_again()
	{
		var calledResourceKey = TideKey.NewKey(TideComponentSchemeType.P256);
		host.OtherResource.Respond = request =>
		{
			if (request.Headers.ContainsKey("Resource-Delegation")) return new HttpResponseMessage(HttpStatusCode.OK);

			// what [RequireExchangeApproval] answers a first request with: its key, and its signature over the token's id
			var tokenId = Tokens.PayloadOf(request.Authorization!["Bearer ".Length..]).GetProperty("jti").GetString();
			var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
			challenge.Headers.Add("Resource-Delegation-Key", Base64UrlEncoder.Encode(calledResourceKey.ToSubjectPublicKeyInfoBytes()));
			challenge.Headers.Add("Resource-Delegation-Challenge", Base64UrlEncoder.Encode(calledResourceKey.Sign(Encoding.UTF8.GetBytes($"resource-token-id-challenge:{tokenId}"))));
			challenge.Headers.Add("Require-Tide-Delegation", "true");
			challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", "DPoP error=\"DelegationProofNotFound\"");
			return challenge;
		};
		var call = FakeCallContext.DPoP();

		await host.InCall(call, async services =>
		{
			var response = await services.GetRequiredService<IAsgardService>().GetHttpClient("analytics").GetAsync("https://analytics.test/api/summary");

			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			Assert.Equal(2, host.OtherResource.Requests.Count);

			// the delegation is for the token that was sent, and for the resource that asked
			var bearer = AsgardTestHost.ExchangedToken(call.AccessToken!.Value, "analytics");
			var delegation = host.OtherResource.Requests[1].Headers["Resource-Delegation"];
			Assert.Equal("delegation+jwt", Tokens.HeaderOf(delegation).GetProperty("typ").GetString());
			Assert.Equal(Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(bearer))), Tokens.PayloadOf(delegation).GetProperty("ath").GetString());
			Assert.Equal(
				Base64UrlEncoder.Encode(SHA256.HashData(calledResourceKey.ToSubjectPublicKeyInfoBytes())),
				Tokens.PayloadOf(delegation).GetProperty("delegate_cnf").GetProperty("spt").GetString());

			// the challenge asked for a Tide delegation as well
			Assert.Contains("Enclave-Resource-Delegation-Signature", host.OtherResource.Requests[1].Headers.Keys);
		});
	}

	[Fact]
	public async Task An_Asgard_error_from_the_other_resource_comes_back_as_an_exception()
	{
		host.OtherResource.Respond = _ =>
		{
			var failed = new HttpResponseMessage(HttpStatusCode.Unauthorized);
			failed.Headers.Add("Asgard-Exception", nameof(AsgardErrorCode.InvalidDoken));
			failed.Headers.Add("Asgard-Detail", "why");
			return failed;
		};

		await host.InCall(FakeCallContext.DPoP(), async services =>
		{
			var client = services.GetRequiredService<IAsgardService>().GetHttpClient("analytics");

			var exception = await Assert.ThrowsAsync<AsgardException>(() => client.GetAsync("https://analytics.test/api/summary"));
			Assert.Equal(AsgardErrorCode.InvalidDoken, exception.Code);
			Assert.Equal("why", exception.ResponseHeaders["Asgard-Detail"]);
		});
	}

	[Fact]
	public async Task The_client_only_sends_what_it_can_secure()
	{
		await host.InCall(FakeCallContext.DPoP(), async services =>
		{
			var asgard = services.GetRequiredService<IAsgardService>();

			// http would go out without mTLS, and the realm CA certifies no client id of this shape
			await Assert.ThrowsAsync<InvalidOperationException>(() => asgard.GetHttpClient("analytics").GetAsync("http://analytics.test/api/summary"));
			Assert.Throws<ArgumentException>(() => asgard.GetHttpClient("analytics,O=someone-else"));
		});

		Assert.Empty(host.OtherResource.Requests);
	}

	[Fact]
	public async Task The_client_cannot_send_outside_a_call()
	{
		using var scope = host.Services.CreateScope();
		var client = scope.ServiceProvider.GetRequiredService<IAsgardService>().GetHttpClient("analytics");

		await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("https://analytics.test/api/summary"));
		Assert.Empty(host.OtherResource.Requests);
	}
}
