using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tide.Asgard.Tests.Support;

/// <summary>
/// Stands in for Tidecloak's enrollment endpoints, on a real local port because enrollment makes its own http client.
/// It takes every request and holds its answer - "still pending" - until <see cref="Release"/>, so a test can see
/// what a host does while Tidecloak has not answered.
/// </summary>
internal sealed class FakeTidecloakEnrollment : IDisposable
{
	private readonly HttpListener listener = new();
	private readonly TaskCompletionSource firstRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public string Url { get; }

	/// <summary>What has been asked so far, as "METHOD last-path-segment".</summary>
	public ConcurrentQueue<string> Requests { get; } = new();

	/// <summary>Completes when the first request arrives.</summary>
	public Task FirstRequest => firstRequest.Task;

	public FakeTidecloakEnrollment()
	{
		Url = $"http://localhost:{FindFreePort()}";
		listener.Prefixes.Add(Url + "/");
		listener.Start();
		_ = Serve();
	}

	/// <summary>Lets every held answer go, and every later one straight through.</summary>
	public void Release() => released.TrySetResult();

	public void Dispose()
	{
		Release();
		listener.Close();
	}

	private async Task Serve()
	{
		try
		{
			while (true)
			{
				var context = await listener.GetContextAsync();
				Requests.Enqueue($"{context.Request.HttpMethod} {context.Request.Url!.Segments[^1]}");
				firstRequest.TrySetResult();
				_ = Answer(context);
			}
		}
		catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
		{
			// the test is over
		}
	}

	private async Task Answer(HttpListenerContext context)
	{
		await released.Task;
		try
		{
			context.Response.OutputStream.Write(Encoding.UTF8.GetBytes("""{"status":"PENDING"}"""));
			context.Response.Close();
		}
		catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
		{
			// the test is over
		}
	}

	private static int FindFreePort()
	{
		using var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		return ((IPEndPoint)probe.LocalEndpoint).Port;
	}
}
