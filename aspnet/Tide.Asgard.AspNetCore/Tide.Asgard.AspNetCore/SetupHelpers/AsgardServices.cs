// Copyright (c) Okta, Inc. and/or its affiliates. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE-APACHE-2.0 in the project root.
// Modifications Copyright (c) Tide Foundation Limited.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tide.Asgard.AspNetCore.Authentication.Middleware;
using Tide.Asgard.Core;
using Tide.Asgard.Core.mTLS;

namespace Tide.Asgard.AspNetCore.Authentication.SetupHelpers;

/// <summary>
/// Registers the services behind Asgard for an ASP.NET application.
/// </summary>
internal static class AsgardServices
{
	/// <summary>
	/// Registers Asgard with the http request as the call it acts for, and with its errors leaving as responses.
	/// </summary>
	public static IServiceCollection AddTideExtensions(
		this IServiceCollection services,
		IConfiguration asgardConfiguration
		)
	{
		// add http context accessor, which the call context is read from
		services.AddHttpContextAccessor();

		// add everything Asgard is made of. A web server is of no use before it can reach Tidecloak, so it waits for
		// an enrollment attempt as it starts
		services.AddAsgardCore<HttpCallContextAccessor>(asgardConfiguration, EnrollmentAtStartup.Awaited);

		// add asgrd exception handler
		services.AddExceptionHandler<AsgardExceptionHandler>();
		services.AddProblemDetails();

		return services;
	}
}
