using Microsoft.Extensions.DependencyInjection;

namespace Tide.Asgard.AspNetCore.Authentication.SetupHelpers;

public static class EventHandlersSetup
{
	public static AsgardWebApiConfigurationBuilder OnEvent(this AsgardWebApiConfigurationBuilder asgardBuilder, AsgardEvent asgardEvent, Func<AsgardEventContext, Task> handler)
	{
		ArgumentNullException.ThrowIfNull(handler);

		asgardBuilder.WebBuilder.Services.AddSingleton(new AsgardEventHandler(asgardEvent, handler));
		return asgardBuilder;
	}
}
