using Cryptide.Key;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ork.Clients.Providers;
using System.Collections.Concurrent;
using Tide.Asgard.Core;
using Tide.Asgard.Core.mTLS;
using Tide.Asgard.Tests.Support;

namespace Tide.Asgard.Tests;

/// <summary>
/// What a host has of its mTLS identity by the time it has started, and what it asks Tidecloak for. The Tidecloak here
/// holds every answer until it is released, so "the host did not wait" is something a test can see without a clock.
/// </summary>
public sealed class EnrollmentAtStartupTests : IDisposable
{
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

	private readonly string folder = Directory.CreateTempSubdirectory("asgard-tests-").FullName;
	private readonly FakeTidecloakEnrollment tidecloak = new();
	private readonly TestRealm realm = new();
	private readonly LogCollector logs = new();

	public void Dispose()
	{
		tidecloak.Dispose();
		Directory.Delete(folder, recursive: true);
	}

	[Fact]
	public async Task A_host_that_waits_does_not_start_until_an_attempt_has_been_made()
	{
		using var host = BuildHost(EnrollmentAtStartup.Awaited);
		Assert.Empty(tidecloak.Requests); // registering Asgard asks Tidecloak nothing

		var starting = host.StartAsync();
		await tidecloak.FirstRequest.WaitAsync(Patience);
		Assert.False(starting.IsCompleted);

		tidecloak.Release();
		await starting.WaitAsync(Patience);

		// the whole attempt: the certificate request, then whether it has been approved
		Assert.Equal(["POST request", "GET status"], tidecloak.Requests);
		Assert.False(Register(host).IsRegistered);
		Assert.True(File.Exists(Path.Combine(folder, "resource.csr")));

		await host.StopAsync();
	}

	[Fact]
	public async Task A_host_that_does_not_wait_starts_at_once_and_makes_its_first_attempt_straight_away()
	{
		using var host = BuildHost(EnrollmentAtStartup.InBackground);

		// Tidecloak has answered nothing, and the host is up
		await host.StartAsync().WaitAsync(Patience);
		Assert.False(Register(host).IsRegistered);

		// attempts are an hour apart in this configuration, so this is the first one and not a retry
		await tidecloak.FirstRequest.WaitAsync(Patience);

		tidecloak.Release();
		await host.StopAsync();
	}

	[Theory]
	[InlineData(nameof(EnrollmentAtStartup.Awaited))]
	[InlineData(nameof(EnrollmentAtStartup.InBackground))]
	public async Task An_identity_enrolled_on_an_earlier_run_is_in_place_once_the_host_has_started(string enrollmentAtStartup)
	{
		realm.WriteEnrolledIdentity(folder);
		using var host = BuildHost(Enum.Parse<EnrollmentAtStartup>(enrollmentAtStartup));

		await host.StartAsync().WaitAsync(Patience);

		Assert.True(Register(host).IsRegistered);
		Assert.True(Register(host).Current!.ClientCertificate.HasPrivateKey);

		// it was all on disk: Tidecloak is not asked, not even in the background
		await host.StopAsync();
		Assert.Empty(tidecloak.Requests);
	}

	[Fact]
	public async Task A_certificate_on_disk_for_another_key_is_refused_and_the_host_still_starts()
	{
		realm.WriteEnrolledIdentity(folder);
		new FileResourceKeyProvider(Path.Combine(folder, "resource.key"), Path.Combine(folder, "tide.key"))
			.SetResourceKey(TideKey.NewKey(TideComponentSchemeType.P256), TideKey.NewKey(TideComponentSchemeType.Ed25519));
		using var host = BuildHost(EnrollmentAtStartup.InBackground);

		await host.StartAsync().WaitAsync(Patience);

		Assert.False(Register(host).IsRegistered);
		Assert.Contains(logs.Messages, message => message.Contains("could not be loaded"));

		// the one-time enrollment token is not spent on files that need a person to look at them
		tidecloak.Release();
		await host.StopAsync();
		Assert.Empty(tidecloak.Requests);
	}

	/// <summary>A host that is not ASP.NET, keeping its files in this test's folder and enrolling with this test's Tidecloak.</summary>
	private IHost BuildHost(EnrollmentAtStartup enrollmentAtStartup)
	{
		var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = folder });
		builder.Configuration.AddInMemoryCollection(AsgardTestHost.CreateConfiguration(folder, tidecloak.Url, realm.PublicKey));
		builder.Logging.ClearProviders();
		builder.Logging.AddProvider(logs);

		builder.Services.AddAsgardCore<TestCallContextAccessor>(builder.Configuration, enrollmentAtStartup);

		return builder.Build();
	}

	private static CertificateRegisterSingleton Register(IHost host) => host.Services.GetRequiredService<CertificateRegisterSingleton>();

	private sealed class LogCollector : ILoggerProvider, ILogger
	{
		public ConcurrentQueue<string> Messages { get; } = new();

		public ILogger CreateLogger(string categoryName) => this;
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
		public bool IsEnabled(LogLevel logLevel) => true;
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			=> Messages.Enqueue(formatter(state, exception));
		public void Dispose() { }
	}
}
