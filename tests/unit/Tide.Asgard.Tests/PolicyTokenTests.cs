using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Tide.Asgard.Core;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// Which token the cache's policy provider reads policies with. It depends on how the call's own token is bound.
/// </summary>
public sealed class PolicyTokenTests : IDisposable
{
	private readonly AsgardTestHost host = new();

	// policies are cached for the whole process, so each test asks for one of its own
	private readonly string policyId = Guid.NewGuid().ToString();

	public void Dispose() => host.Dispose();

	[Fact]
	public async Task A_call_with_an_mTLS_bound_token_reads_policies_with_that_token()
	{
		var call = FakeCallContext.MTLS();

		await host.InCall(call, async services =>
		{
			var cache = services.GetRequiredService<IAsgardCache>();
			Assert.True(cache.PolicyProvider.isAuthenticated);

			await cache.GetPolicy(policyId);

			var sent = Assert.Single(host.Tidecloak.Requests);
			Assert.EndsWith($"/tide-policy/find/{policyId}", sent.Url.AbsolutePath);
			Assert.Equal($"Bearer {call.AccessToken!.Value}", sent.Authorization);
		});
	}

	[Fact]
	public async Task A_call_with_a_DPoP_bound_token_reads_policies_with_the_token_it_is_exchanged_for()
	{
		var call = FakeCallContext.DPoP();

		await host.InCall(call, async services =>
		{
			var cache = services.GetRequiredService<IAsgardCache>();
			Assert.False(cache.PolicyProvider.isAuthenticated);

			await services.GetRequiredService<IAsgardService>().ExchangeContextTokenForApplicationToken();
			await cache.GetPolicy(policyId);

			Assert.Equal($"Bearer {AsgardTestHost.ExchangedToken(call.AccessToken!.Value)}", host.Tidecloak.Requests.Last().Authorization);
		});
	}

	[Fact]
	public async Task The_token_of_a_call_that_is_not_authenticated_is_never_handed_to_the_policy_provider()
	{
		var call = new FakeCallContext { User = new(new ClaimsIdentity()), AccessToken = new("not even a token", TokenBinding.mTLS) };

		await host.InCall(call, services =>
		{
			Assert.False(services.GetRequiredService<IAsgardCache>().PolicyProvider.isAuthenticated);
			return Task.CompletedTask;
		});
	}
}
