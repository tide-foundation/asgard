using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Tide.Asgard.AspNetCore.Authentication;
using Tide.Asgard.Core;

namespace Tide.Asgard.Tests;

/// <summary>
/// The call context ASP.NET supplies: a view over the http request.
/// </summary>
public sealed class HttpCallContextTests
{
	[Theory]
	[InlineData("DPoP the-token", nameof(TokenBinding.DPoP))]
	[InlineData("dpop the-token", nameof(TokenBinding.DPoP))]
	[InlineData("Bearer the-token", nameof(TokenBinding.mTLS))]
	[InlineData("bearer  the-token ", nameof(TokenBinding.mTLS))]
	public void The_Authorization_header_gives_the_access_token_and_its_scheme_the_binding(string authorization, string binding)
	{
		var httpContext = new DefaultHttpContext();
		httpContext.Request.Headers.Authorization = authorization;

		var accessToken = new HttpCallContext(httpContext).AccessToken;

		Assert.NotNull(accessToken);
		Assert.Equal("the-token", accessToken.Value);
		Assert.Equal(binding, accessToken.Binding.ToString());
	}

	[Theory]
	[InlineData(null)]
	[InlineData("Basic dXNlcjpwYXNzd29yZA==")]
	public void A_request_without_a_token_Asgard_reads_has_no_access_token(string? authorization)
	{
		var httpContext = new DefaultHttpContext();
		if (authorization != null) httpContext.Request.Headers.Authorization = authorization;

		Assert.Null(new HttpCallContext(httpContext).AccessToken);
	}

	[Fact]
	public void The_callers_approval_is_read_from_where_the_approval_filter_leaves_it()
	{
		var httpContext = new DefaultHttpContext();
		var call = new HttpCallContext(httpContext);

		Assert.Null(call.DelegationProof);
		Assert.Null(call.TideDelegationSignature);

		// the call context is a view: what the pipeline produces later is there when it is asked for
		httpContext.Items[HttpCallContext.DELEGATION_PROOF_ITEM] = "delegation-proof";
		httpContext.Items[HttpCallContext.TIDE_DELEGATION_SIGNATURE_ITEM] = "tide-signature";

		Assert.Equal("delegation-proof", call.DelegationProof);
		Assert.Equal("tide-signature", call.TideDelegationSignature);
	}

	[Fact]
	public void The_user_the_headers_and_the_services_are_the_requests_own()
	{
		using var requestServices = new ServiceCollection().BuildServiceProvider();
		var httpContext = new DefaultHttpContext
		{
			User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("jti", "token-id")], authenticationType: "test")),
			RequestServices = requestServices
		};
		httpContext.Request.Headers["Asgard-Trace"] = "trace-1";

		var call = new HttpCallContext(httpContext);

		Assert.Same(httpContext.User, call.User);
		Assert.Same(requestServices, call.Services);
		Assert.Equal(["trace-1"], call.Headers.Single(header => header.Key == "Asgard-Trace").Value);
	}

	[Fact]
	public void The_call_being_served_is_the_current_http_request_and_there_is_none_outside_one()
	{
		var httpContextAccessor = new HttpContextAccessor();
		var accessor = new HttpCallContextAccessor(httpContextAccessor);

		Assert.Null(accessor.Current);
		Assert.Throws<InvalidOperationException>(() => accessor.GetRequiredCallContext());

		var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
		httpContextAccessor.HttpContext = httpContext;

		Assert.Same(httpContext.User, accessor.GetRequiredCallContext().User);
	}
}
