// Copyright (c) Tide Foundation Limited.
// Licensed under the Apache License, Version 2.0. See LICENSE-APACHE-2.0 in the project root.

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Tide.Asgard.AspNetCore.Authentication.mTLS;

/// <summary>
/// The realm's latest revocation list, as the TLS callbacks see it. The callbacks only read this cache: the list is
/// fetched by <see cref="RealmRevocationRefresher"/> in the background, so no handshake waits on the network.
/// </summary>
/// <remarks>
/// Fails closed. Until a list has been fetched, every certificate is refused. Once the last list has passed its
/// nextUpdate, every certificate is refused again. A realm that has never published a list (Tidecloak answers 404) is the
/// one case that accepts without one, the same as nginx, which only loads a CRL once the realm has issued one.
/// </remarks>
internal sealed class RealmRevocationCache
{
	private volatile State? state;

	/// <summary>Replaces the cached state with a list that has been verified against the realm root CA.</summary>
	public void Update(RealmRevocationList list) => state = new State(list);

	/// <summary>Records that the realm has not issued a revocation list yet.</summary>
	public void MarkNotPublished() => state = new State(null);

	/// <summary>
	/// Whether a certificate that already chains to the realm root CA may still be used. It never goes to the network.
	/// </summary>
	/// <param name="reason">Why the certificate is refused; empty when it is accepted.</param>
	public bool IsAcceptable(X509Certificate2 certificate, DateTimeOffset now, out string reason)
	{
		var current = state;
		if (current == null)
		{
			reason = "no revocation list has been fetched from Tidecloak yet";
			return false;
		}

		if (current.List == null)
		{
			reason = string.Empty;
			return true;
		}

		if (now > current.List.NextUpdate)
		{
			reason = $"the realm's revocation list expired at {current.List.NextUpdate:O}";
			return false;
		}

		if (current.List.IsRevoked(certificate))
		{
			reason = "its serial number is on the realm's revocation list";
			return false;
		}

		reason = string.Empty;
		return true;
	}

	/// <param name="List">The verified list, or null when the realm has not issued one.</param>
	private sealed record State(RealmRevocationList? List);
}

/// <summary>
/// Keeps <see cref="RealmRevocationCache"/> current by fetching the realm's revocation list from Tidecloak's public
/// realm endpoint. The list is verified against the realm root CA the resource has enrolled with, so until enrollment
/// there is nothing to verify it with and nothing is fetched.
/// </summary>
internal sealed class RealmRevocationRefresher(
	CertificateRegisterSingleton register,
	RealmRevocationCache cache,
	IHttpClientFactory httpClientFactory,
	Uri crlUri,
	ILogger<RealmRevocationRefresher> logger) : BackgroundService
{
	/// <summary>How often a list is refetched. Tidecloak issues a list valid for a day, so this is far inside its window.</summary>
	internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

	/// <summary>How soon to try again after a fetch that failed. The cache keeps serving the last good list until it expires.</summary>
	internal static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

	/// <summary>How often to check for enrollment while it is still pending.</summary>
	internal static readonly TimeSpan EnrollmentPollInterval = TimeSpan.FromSeconds(5);

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			var wait = EnrollmentPollInterval;
			if (register.Current is { } credentials)
			{
				wait = await RefreshAsync(credentials.TrustBundle, stoppingToken) ? RefreshInterval : RetryInterval;
			}

			try
			{
				await Task.Delay(wait, stoppingToken);
			}
			catch (OperationCanceledException)
			{
				return;
			}
		}
	}

	/// <returns>True when the realm's state is known (a verified list, or none published); false when the fetch failed.</returns>
	private async Task<bool> RefreshAsync(X509Certificate2 trustBundle, CancellationToken stoppingToken)
	{
		try
		{
			var client = httpClientFactory.CreateClient();
			using var response = await client.GetAsync(crlUri, stoppingToken);

			if (response.StatusCode == HttpStatusCode.NotFound)
			{
				cache.MarkNotPublished();
				return true;
			}

			response.EnsureSuccessStatusCode();
			var list = RealmRevocationList.Parse(await response.Content.ReadAsByteArrayAsync(stoppingToken), trustBundle);
			cache.Update(list);
			return true;
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception exception)
		{
			logger.LogWarning(exception, "Could not refresh the realm's revocation list from {Url}; certificates are refused once the last list expires", crlUri);
			return false;
		}
	}
}
