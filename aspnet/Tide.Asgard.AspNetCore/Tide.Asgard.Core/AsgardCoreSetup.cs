// Copyright (c) Okta, Inc. and/or its affiliates. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE-APACHE-2.0 in the project root.
// Modifications Copyright (c) Tide Foundation Limited.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ork.Clients;
using Ork.Clients.Providers;
using System.Diagnostics.CodeAnalysis;
using Tide.Asgard.Core.mTLS;
using Tide.Asgard.Core.PolicyHelpers;
using Tide.Asgard.Core.TokenExchange;
using static Tide.Asgard.Core.TidecloakAdapter;

namespace Tide.Asgard.Core;

/// <summary>
/// Registers the services behind Asgard: token exchange, locking, policies and this resource's mTLS identity.
/// </summary>
internal static class AsgardCoreSetup
{
	/// <summary>
	/// Registers everything in Asgard that is the same whatever hosts it. A host calls this once, and gives the two
	/// things only it can know: where the call being served is found, and whether it can wait for Tidecloak as it
	/// starts. Anything else a host needs - ASP.NET turns Asgard's errors into responses - it registers itself.
	/// </summary>
	/// <typeparam name="TCallContextAccessor">The host's way of giving Asgard the call it is acting for.</typeparam>
	/// <param name="configuration">Holds the Tidecloak adaptor in its Keycloak section, and this resource's own settings in its Asgard section.</param>
	/// <param name="enrollmentAtStartup">Whether the host waits for an enrollment attempt before it starts.</param>
	internal static IServiceCollection AddAsgardCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TCallContextAccessor>(
		this IServiceCollection services,
		IConfiguration configuration,
		EnrollmentAtStartup enrollmentAtStartup
		)
		where TCallContextAccessor : class, ICallContextAccessor
	{
		var configurationSection = GetKeycloakSection(configuration);

		string baseRealmUrl = GetBaseRealmUrl(configurationSection);

		// add resource key provider, which keeps this resource's keys in files
		var (identityKeyPath, tideKeyPath) = GetResourceKeyPaths(configuration);
		IResourceKeyProvider resourceKeyProvider = new FileResourceKeyProvider(identityKeyPath, tideKeyPath);
		services.AddSingleton(resourceKeyProvider);

		// add the tide client manager provider
		var tideClientManagerProvider = new TideClientManagerProvider(
			baseRealmUrl,
			resourceKeyProvider,
			configurationSection["homeOrkUrl"],
			configurationSection["thresholdT"] == null ? null : int.Parse(configurationSection["thresholdT"]!)
			);
		services.AddSingleton(tideClientManagerProvider);

		var asgardSettings = new AsgardSettings(
			GetClientId(configurationSection),
			GetRealm(configurationSection),
			configurationSection["vendorId"] ?? throw new InvalidOperationException("Missing required configuration: vendorId")
		);
		services.AddSingleton(asgardSettings);

		// add the host's call context accessor
		services.AddSingleton<ICallContextAccessor, TCallContextAccessor>();

		// add token exchange service
		services.TryAddScoped<ITokenExchangeService, TokenExchangeService>();

		// add default cache service
		services.AddScoped<IAsgardCache, DefaultAsgardCache>();

		// add default tidecloak policy provider
		services.AddScoped<IPolicyProvider, TidecloakPolicyProvider>();

		// add asgard service
		services.AddScoped<IAsgardService, AsgardService>();

		// add the clients that call other resources over mTLS
		MTLSClientSetup.AddResourceClients(services);

		// add the tidecloak client with correct credentials
		// an auth-server-url it refuses stops startup here, before the one-time enrollment token is spent
		MTLSClientSetup.AddTidecloakClient(services, baseRealmUrl, GetRealm(configurationSection));

		// enroll this resource's mTLS identity, and keep trying in the background until Tidecloak approves it
		MTLSClientSetup.AddResourceIdentity(services, configurationSection, GetResourceIdentityPaths(configuration), enrollmentAtStartup);

		return services;
	}
}
