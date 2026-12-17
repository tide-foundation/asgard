// Copyright (c) Okta, Inc. and/or its affiliates. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE-APACHE-2.0 in the project root.
// Modifications Copyright (c) Tide Foundation Limited.

using Cryptide.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ork.Clients.Providers;
using System.Net.Security;
using static Tide.Asgard.Core.mTLS.RealmCertificateValidation;

namespace Tide.Asgard.Core.mTLS;

/// <summary>
/// Registers this resource's mTLS identity and the http clients that use it.
/// </summary>
internal static class MTLSClientSetup
{
	/// <summary>
	/// Registers this resource's mTLS credentials and the service that enrolls them. Nothing is enrolled here: the
	/// <see cref="ResourceIdentityEnrollmentService"/> does that from when the host starts.
	/// </summary>
	internal static void AddResourceIdentity(IServiceCollection services, IConfigurationSection configurationSection, ResourceIdentityPaths identityPaths, EnrollmentAtStartup enrollmentAtStartup)
	{
		// the register is the http clients' only source of mTLS credentials. It starts out empty, and the enrollment
		// service fills it in once Tidecloak has approved this resource's certificate.
		services.AddSingleton<CertificateRegisterSingleton>();

		services.AddHostedService(serviceProvider => new ResourceIdentityEnrollmentService(
			configurationSection,
			serviceProvider.GetRequiredService<IResourceKeyProvider>(),
			serviceProvider.GetRequiredService<CertificateRegisterSingleton>(),
			identityPaths,
			enrollmentAtStartup,
			serviceProvider.GetRequiredService<ILogger<ResourceIdentityEnrollmentService>>()));
	}

	/// <summary>
	/// Registers the "Tidecloak" http client for mutual TLS. The resource's signed certificate is presented as the
	/// client certificate, and Tidecloak's server certificate has to chain to the realm's root CA rather than to
	/// whatever the machine trust store happens to contain.
	/// </summary>
	internal static void AddTidecloakClient(IServiceCollection services, string baseRealmUrl, string realm)
	{
		// The reverse proxy in front of Tidecloak serves each realm on its own "{DomainSafeRealmName}.client.{domain}"
		// vhost and selects that realm's certificate from the server name. The name comes from Cryptide, which the ORKs
		// certify it with too; it refuses a Tidecloak host that is an IP address, not ASCII, or ends with a dot.
		var configuredUri = new Uri(baseRealmUrl);
		string realmHost;
		try
		{
			realmHost = RealmHostName.Build(realm, configuredUri);
		}
		catch (ArgumentException exception) when (exception.ParamName == "frontend")
		{
			// Cryptide refuses the host under its 'frontend' parameter; a realm name it cannot encode is not caught here.
			// Only the host is named - the rest of the url can carry user info.
			throw new InvalidOperationException(
				$"The Tidecloak 'auth-server-url' host '{configuredUri.Host}' must be a DNS host name: not an IP address, without a trailing dot, and ASCII only (punycode for an internationalised name)",
				exception);
		}

		var realmUri = new UriBuilder(configuredUri)
		{
			Scheme = Uri.UriSchemeHttps,
			Host = realmHost,
			Port = 8443
		}.Uri;

		services.AddHttpClient("Tidecloak", client =>
		{
			client.BaseAddress = realmUri;
		})
		.AddHttpMessageHandler(serviceProvider => new ResourceIdentityRequiredHandler(
			serviceProvider.GetRequiredService<CertificateRegisterSingleton>(),
			serviceProvider.GetRequiredService<ILogger<ResourceIdentityRequiredHandler>>()))
		.ConfigurePrimaryHttpMessageHandler(serviceProvider =>
		{
			var register = serviceProvider.GetRequiredService<CertificateRegisterSingleton>();
			var logger = serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RealmCertificateValidation));
			return new SocketsHttpHandler
			{
				SslOptions = new SslClientAuthenticationOptions
				{
					LocalCertificateSelectionCallback = (_, _, _, _, _) => register.Current?.ClientCertificate!,
					RemoteCertificateValidationCallback = (_, serverCertificate, _, errors) =>
						register.Current is { } credentials && ValidateTidecloakCertificate(serverCertificate, errors, credentials, realm, logger),
					CertificateChainPolicy = CreateHandshakeChainPolicy()
				}
			};
		});
	}

	/// <summary>
	/// Registers the http clients that call other resources over mutual TLS. Each is named for the resource it calls,
	/// and configured by <see cref="MTLSAsgardClientOptions"/> the first time it is asked for.
	/// </summary>
	internal static void AddResourceClients(IServiceCollection services)
	{
		services.AddHttpClient(); // the factory the clients come from
		services.AddTransient<AsgardMessageHandler>();
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<HttpClientFactoryOptions>, MTLSAsgardClientOptions>());
	}
}
