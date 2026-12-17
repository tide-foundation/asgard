using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ork.Clients.Providers;
using System.Globalization;

namespace Tide.Asgard.Core.mTLS;

/// <summary>
/// Whether a host waits for Tidecloak as it starts. An identity enrolled on an earlier run is read from disk before the
/// host starts either way, as that takes no request - the choice is about one that still has to be asked for.
/// </summary>
internal enum EnrollmentAtStartup
{
	/// <summary>
	/// The host does not start until one attempt has been made. For a host that is of no use before it reaches
	/// Tidecloak, like a web server: an approval that landed while it was down is collected before its first request.
	/// </summary>
	Awaited,
	/// <summary>
	/// The host starts at once, and every attempt is made in the background - the first of them straight away. For a
	/// host that something is waiting on, like a process that has to answer the parent that launched it.
	/// </summary>
	InBackground
}

/// <summary>
/// Enrolls the resource identity, and goes on trying in the background for as long as that takes. A certificate request
/// has to be approved by a human in Tidecloak, so the resource would otherwise have to be started, stopped once the
/// approval lands, and started again. Instead the host comes up without credentials - the "Tidecloak" client rejects
/// every connection while that is the case - and this service keeps asking until the signed certificate is collectable,
/// at which point it publishes the credentials to <see cref="CertificateRegisterSingleton"/> and stops.
/// </summary>
internal sealed class ResourceIdentityEnrollmentService(
	IConfigurationSection configurationSection,
	IResourceKeyProvider resourceKeyProvider,
	CertificateRegisterSingleton register,
	ResourceIdentityPaths paths,
	EnrollmentAtStartup enrollmentAtStartup,
	ILogger<ResourceIdentityEnrollmentService> logger) : BackgroundService
{
	private const int POLL_INTERVAL_DEFAULT_SECONDS = 60;

	/// <summary>
	/// How long to wait between enrollment attempts. Read from 'enrollment_poll_interval_seconds' in the Keycloak
	/// configuration section, defaulting to <see cref="POLL_INTERVAL_DEFAULT_SECONDS"/>.
	/// </summary>
	private readonly TimeSpan PollInterval = GetPollInterval(configurationSection);

	private static TimeSpan GetPollInterval(IConfigurationSection section)
	{
		var configured = section["enrollment_poll_interval_seconds"];
		if (configured == null) return TimeSpan.FromSeconds(POLL_INTERVAL_DEFAULT_SECONDS);

		if (!double.TryParse(configured, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
			throw new InvalidOperationException($"'enrollment_poll_interval_seconds' must be a positive number of seconds, but was '{configured}'");

		return TimeSpan.FromSeconds(seconds);
	}

	/// <summary>
	/// What is done before the host finishes starting. A resource that enrolled on an earlier run has its credentials
	/// by then, whatever the host; one that has not gets an attempt first only if the host waits for one.
	/// </summary>
	public override async Task StartAsync(CancellationToken cancellationToken)
	{
		if (!TryLoad() && enrollmentAtStartup == EnrollmentAtStartup.Awaited) await TryEnroll();

		await base.StartAsync(cancellationToken);
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		// a host that did not wait for an attempt as it started gets its first one now, not an interval from now
		if (!register.IsRegistered && enrollmentAtStartup == EnrollmentAtStartup.InBackground) await TryEnroll();

		// the identity is collected - there is nothing left to wait for
		if (register.IsRegistered) return;

		logger.LogWarning(
			"The resource identity is not enrolled yet, so calls to Tidecloak will fail. Approve the certificate request in Tidecloak - this will be retried every {PollInterval}.",
			PollInterval);

		using var timer = new PeriodicTimer(PollInterval);

		try
		{
			while (await timer.WaitForNextTickAsync(stoppingToken))
			{
				if (await TryEnroll()) return;
			}
		}
		catch (OperationCanceledException)
		{
			// the host is shutting down before the identity was ever approved
		}
	}

	/// <summary>
	/// Takes up an identity that is already on disk. True once the credentials are in the register.
	/// </summary>
	private bool TryLoad()
	{
		try
		{
			return ResourceIdentityEnrollment.TryLoadResourceIdentity(configurationSection, resourceKeyProvider, register, paths);
		}
		catch (Exception exception)
		{
			// what is on disk is not this resource's identity, or cannot be read. The host starts without it
			logger.LogWarning(exception, "The resource identity on disk could not be loaded.");
			return false;
		}
	}

	/// <summary>
	/// One enrollment attempt, which asks Tidecloak when there is no identity on disk. True once the credentials are in
	/// the register. An attempt that fails is logged and not thrown: Tidecloak being unreachable is not fatal, and the
	/// next attempt may find it.
	/// </summary>
	private async Task<bool> TryEnroll()
	{
		try
		{
			if (await ResourceIdentityEnrollment.TryRegisterResourceIdentity(configurationSection, resourceKeyProvider, register, paths, logger))
			{
				logger.LogInformation("Resource identity enrolled. The Tidecloak mTLS client is now usable.");
				return true;
			}

			logger.LogWarning("The certificate request is still awaiting approval in Tidecloak.");
		}
		catch (Exception exception)
		{
			logger.LogWarning(exception, "Resource identity enrollment attempt failed. Retrying in {PollInterval}.", PollInterval);
		}

		return false;
	}
}
