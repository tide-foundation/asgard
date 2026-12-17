namespace Tide.Asgard.Core;

/// <summary>
/// Gives the <see cref="ICallContext"/> of the call being served. It is a singleton that looks the call up each time
/// it is asked, so it can be held by anything - including what outlives a single call.
/// </summary>
internal interface ICallContextAccessor
{
	/// <summary>The call being served where this is read, or null where none is - at startup, or in a background task.</summary>
	ICallContext? Current { get; }
}

internal static class CallContextAccessorExtensions
{
	/// <summary>The call being served where this is read.</summary>
	/// <exception cref="InvalidOperationException">No call is being served there.</exception>
	public static ICallContext GetRequiredCallContext(this ICallContextAccessor accessor)
		=> accessor.Current ?? throw new InvalidOperationException("No call is being served here. Asgard acts for the caller of a call, so it can only be used while one is handled - under ASP.NET, in a controller.");
}
