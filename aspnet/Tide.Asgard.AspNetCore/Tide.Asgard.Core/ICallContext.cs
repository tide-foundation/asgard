using System.Security.Claims;

namespace Tide.Asgard.Core;

/// <summary>
/// The call this resource is serving: who made it, with which access token, and what they approved this resource to do
/// for them. Whatever hosts Asgard fills it in - ASP.NET from the http request - and everything in Asgard that acts for
/// a caller reads it here, so none of it depends on how the call arrived.
/// </summary>
internal interface ICallContext
{
	/// <summary>The claims of the access token the call was made with, once the host has validated it.</summary>
	ClaimsPrincipal User { get; }

	/// <summary>The access token the call was made with, or null when it came with none that Asgard reads.</summary>
	AccessToken? AccessToken { get; }

	/// <summary>
	/// The caller's signed approval for this resource to act for them - a delegation+jwt - once the host has validated
	/// it. Null when the call came without one.
	/// </summary>
	string? DelegationProof { get; }

	/// <summary>
	/// The signature of the caller's Tide session key over the <see cref="DelegationProof"/>, once the host has
	/// validated it. Null when the call came without one - it is only needed to act on the Tide network.
	/// </summary>
	string? TideDelegationSignature { get; }

	/// <summary>The headers the call arrived with. A host that has none gives none.</summary>
	IEnumerable<KeyValuePair<string, IEnumerable<string?>>> Headers { get; }

	/// <summary>
	/// The services of the scope the call is served in. An http client's handlers outlive that scope, and reach the
	/// call's own services through here.
	/// </summary>
	IServiceProvider Services { get; }
}

/// <summary>An access token exactly as it was sent, and how it is bound to the one who sent it.</summary>
internal sealed record AccessToken(string Value, TokenBinding Binding);

/// <summary>
/// What ties an access token to its sender, so that it is of no use to anyone else who gets hold of it.
/// </summary>
internal enum TokenBinding
{
	/// <summary>Bound to a key the sender signs a proof with on every call - its cnf claim holds the key's jkt.</summary>
	DPoP,
	/// <summary>Bound to the TLS client certificate the sender connects with - its cnf claim holds the certificate's x5t#S256.</summary>
	mTLS
}
