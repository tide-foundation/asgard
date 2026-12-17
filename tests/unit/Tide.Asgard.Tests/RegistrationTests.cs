using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tide.Asgard.AspNetCore.Authentication;
using Tide.Asgard.AspNetCore.Authentication.Middleware;
using Tide.Asgard.AspNetCore.Authentication.SetupHelpers;
using Tide.Asgard.Core;
using Tide.Asgard.Core.mTLS;
using Tide.Asgard.Core.PolicyHelpers;
using Tide.Asgard.Core.TokenExchange;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// Registering Asgard. A service that is missing only shows when something asks for it, so these ask.
/// </summary>
public sealed class RegistrationTests
{
	[Fact]
	public async Task One_call_registers_everything_a_host_needs()
	{
		// the test host makes that one call, and has the container check every registration
		using var host = new AsgardTestHost();

		await host.InCall(FakeCallContext.DPoP(), services =>
		{
			Assert.NotNull(services.GetRequiredService<IAsgardService>());
			Assert.NotNull(services.GetRequiredService<ITokenExchangeService>());
			Assert.NotNull(services.GetRequiredService<IAsgardCache>());
			Assert.NotNull(services.GetRequiredService<IPolicyProvider>());
			Assert.IsType<TestCallContextAccessor>(services.GetRequiredService<ICallContextAccessor>());
			Assert.Contains(services.GetServices<IHostedService>(), service => service is ResourceIdentityEnrollmentService);

			var settings = services.GetRequiredService<IAsgardService>().GetSettings();
			Assert.Equal((AsgardTestHost.CLIENT_ID, AsgardTestHost.REALM, "test-vendor"), (settings.ClientName, settings.RealmName, settings.VendorId));
			return Task.CompletedTask;
		});
	}

	[Fact]
	public void A_Tidecloak_address_the_realm_cannot_be_reached_at_stops_registration()
	{
		// an IP address has no name for the realm's certificate to cover. Failing here is failing before anything enrolls
		var configuration = new ConfigurationBuilder().AddInMemoryCollection(AsgardTestHost.CreateConfiguration("unused", "https://10.0.0.1")).Build();

		Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAsgardCore<TestCallContextAccessor>(configuration, EnrollmentAtStartup.InBackground));
	}

	[Fact]
	public async Task ASP_NET_registers_Asgard_around_the_http_request()
	{
		var folder = Directory.CreateTempSubdirectory("asgard-tests-").FullName;
		try
		{
			var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = folder });
			builder.Configuration.AddInMemoryCollection(AsgardTestHost.CreateConfiguration(folder, "https://tidecloak.test"));
			builder.Host.UseDefaultServiceProvider(options => (options.ValidateOnBuild, options.ValidateScopes) = (true, true));

			// the application's own two lines. The host is built and never started, so nothing enrolls
			builder.AddAsgard().RequireTokenBinding(options => options.SupportBindings = Binding.DPoP | Binding.mTLS);
			await using var app = builder.Build();

			Assert.IsType<HttpCallContextAccessor>(app.Services.GetRequiredService<ICallContextAccessor>());
			Assert.Contains(app.Services.GetServices<IExceptionHandler>(), handler => handler is AsgardExceptionHandler);

			await using var request = app.Services.CreateAsyncScope();
			Assert.NotNull(request.ServiceProvider.GetRequiredService<IAsgardService>());
			Assert.NotNull(request.ServiceProvider.GetRequiredService<ITokenExchangeService>());
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}
}
