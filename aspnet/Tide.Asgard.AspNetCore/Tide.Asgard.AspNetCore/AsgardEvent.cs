namespace Tide.Asgard.AspNetCore.Authentication;

public enum AsgardEvent
{
	CertificateRequested,
	/// <summary>Not raised for a certificate loaded from disk.</summary>
	CertificateApproved,
	/// <summary>Raised on every failed attempt.</summary>
	CertificateRequestedError,
	/// <summary>Raised on every failed attempt.</summary>
	CertificateFetchError,
}

public sealed record AsgardEventContext(AsgardEvent Event, IServiceProvider Services, Exception? Exception);
