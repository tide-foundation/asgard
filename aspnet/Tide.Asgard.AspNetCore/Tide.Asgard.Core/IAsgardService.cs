namespace Tide.Asgard.Core;

/// <summary>
/// What an application does through Asgard for the caller it is serving.
/// </summary>
public interface IAsgardService
{
	/// <summary>
	/// A context to lock and unlock the caller's data in.
	/// </summary>
	/// <param name="clientIdForContext">The client whose roles decide what may be locked and unlocked, when that is not this resource.</param>
	ILockContext CreateLockContext(string? clientIdForContext = null);
	/// <summary>
	/// An http client that calls another resource over mutual TLS and manages resource delegation flows for you.
	/// </summary>
	/// <param name="resourceClientId">The client id of the resource to call.</param>
	HttpClient GetHttpClient(string resourceClientId);
	/// <summary>
	/// Returns the application access token for the current context. This token is used by the application to perform actions on behalf of the user/resource.
	/// </summary>
	/// <param name="requestedClient">The client the token is for, when that is not this resource.</param>
	Task<string> ExchangeContextTokenForApplicationToken(string? requestedClient = null);
	AsgardSettings GetSettings();
}
