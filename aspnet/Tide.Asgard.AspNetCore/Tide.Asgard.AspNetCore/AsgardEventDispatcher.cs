using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Tide.Asgard.AspNetCore.Authentication;

internal sealed record AsgardEventHandler(AsgardEvent Event, Func<AsgardEventContext, Task> Handler);

internal sealed class AsgardEventDispatcher(IEnumerable<AsgardEventHandler> handlers, IServiceScopeFactory scopeFactory, ILogger<AsgardEventDispatcher> logger)
{
	public async Task Raise(AsgardEvent asgardEvent, Exception? exception = null)
	{
		foreach (var registration in handlers.Where(h => h.Event == asgardEvent))
		{
			await using var scope = scopeFactory.CreateAsyncScope();
			try
			{
				await registration.Handler(new AsgardEventContext(asgardEvent, scope.ServiceProvider, exception));
			}
			catch (Exception handlerException)
			{
				logger.LogError(handlerException, "A handler for the Asgard event {AsgardEvent} threw.", asgardEvent);
			}
		}
	}
}
