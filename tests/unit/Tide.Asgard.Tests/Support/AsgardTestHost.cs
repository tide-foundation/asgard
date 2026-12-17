using Cryptide.Key;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Ork.Clients.Providers;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Tide.Asgard.Core;
using Tide.Asgard.Core.mTLS;

namespace Tide.Asgard.Tests.Support;

/// <summary>
/// Asgard as a host that is not ASP.NET registers it - one call to <see cref="AsgardCoreSetup.AddAsgardCore"/> - with
/// its two http ends replaced by stand-ins: <see cref="Tidecloak"/>, and <see cref="OtherResource"/> for every
/// resource it calls. The host is never started, so nothing enrolls: the resource is given its keys and credentials
/// here, as if it had.
/// </summary>
internal sealed class AsgardTestHost : IDisposable
{
	public const string CLIENT_ID = "test-client";
	public const string REALM = "test-realm";

	private readonly string folder = Directory.CreateTempSubdirectory("asgard-tests-").FullName;

	public StubHandler Tidecloak { get; } = new() { Respond = AnswerAsTidecloak };
	public StubHandler OtherResource { get; } = new();
	public ServiceProvider Services { get; }

	public AsgardTestHost()
	{
		var configuration = new ConfigurationBuilder().AddInMemoryCollection(CreateConfiguration(folder, "https://tidecloak.test")).Build();

		var services = new ServiceCollection();
		services.AddLogging();
		services.AddAsgardCore<TestCallContextAccessor>(configuration, EnrollmentAtStartup.InBackground);

		services.AddHttpClient("Tidecloak").ConfigurePrimaryHttpMessageHandler(() => Tidecloak);
		services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder =>
		{
			if (builder.Name!.StartsWith(MTLSAsgardClientOptions.NAME_PREFIX)) builder.PrimaryHandler = OtherResource;
		}));

		// the container checks every registration as it is built, and that nothing scoped is resolved outside a scope
		Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

		Services.GetRequiredService<IResourceKeyProvider>().SetResourceKey(TideKey.NewKey(TideComponentSchemeType.P256), TideKey.NewKey(TideComponentSchemeType.Ed25519));
		using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		var certificate = new CertificateRequest($"CN=client_{CLIENT_ID}", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
		Services.GetRequiredService<CertificateRegisterSingleton>().Register(certificate, certificate);
	}

	/// <summary>
	/// Serves <paramref name="call"/>: it is the current call for as long as <paramref name="body"/> runs, in a scope of
	/// its own.
	/// </summary>
	public async Task InCall(FakeCallContext call, Func<IServiceProvider, Task> body)
	{
		await using var scope = Services.CreateAsyncScope();
		call.Services = scope.ServiceProvider;

		var accessor = (TestCallContextAccessor)Services.GetRequiredService<ICallContextAccessor>();
		accessor.Current = call;
		try
		{
			await body(scope.ServiceProvider);
		}
		finally
		{
			accessor.Current = null;
		}
	}

	/// <summary>The token <see cref="Tidecloak"/> gives in exchange for <paramref name="subjectToken"/>.</summary>
	public static string ExchangedToken(string subjectToken, string? audience = null) => Tokens.Jwt($"exchanged:{audience ?? CLIENT_ID}:{subjectToken}");

	/// <summary>
	/// The configuration of a resource that keeps its files in <paramref name="folder"/>: a Tidecloak adaptor, and this
	/// resource's own settings.
	/// </summary>
	/// <param name="realmKey">The realm's Ed25519 public key, as the adaptor's jwk carries it.</param>
	public static Dictionary<string, string?> CreateConfiguration(string folder, string authServerUrl, string realmKey = "11qYAYKxCrfVS_7TyWQHOg7hcvPapiMlrwIaaPcHURo") => new()
	{
		["Keycloak:realm"] = REALM,
		["Keycloak:resource"] = CLIENT_ID,
		["Keycloak:auth-server-url"] = authServerUrl,
		["Keycloak:vendorId"] = "test-vendor",
		["Keycloak:enrollment_token"] = "not-a-real-token",
		["Keycloak:enrollment_poll_interval_seconds"] = "3600",
		["Keycloak:jwk:keys:0:kty"] = "OKP",
		["Keycloak:jwk:keys:0:crv"] = "Ed25519",
		["Keycloak:jwk:keys:0:x"] = realmKey,
		["Asgard:identity_key_path"] = Path.Combine(folder, "resource.key"),
		["Asgard:tide_key_path"] = Path.Combine(folder, "tide.key"),
		["Asgard:certificate_path"] = Path.Combine(folder, "resource.crt"),
		["Asgard:root_ca_path"] = Path.Combine(folder, "root.crt"),
		["Asgard:certificate_request_path"] = Path.Combine(folder, "resource.csr"),
	};

	public void Dispose()
	{
		Services.Dispose();
		Directory.Delete(folder, recursive: true);
	}

	private static HttpResponseMessage AnswerAsTidecloak(SentRequest request)
	{
		if (request.Url.AbsolutePath.EndsWith("/protocol/openid-connect/token"))
		{
			var token = ExchangedToken(request.Form["subject_token"]!, request.Form["audience"]);
			// a doken only comes with a Tide-secured approval
			var doken = request.Form["tide_delegation"] is null ? "" : $$""","doken":"doken:{{request.Form["audience"] ?? CLIENT_ID}}" """;
			return StubHandler.Json($$"""{"access_token":"{{token}}","expires_in":300{{doken}}}""");
		}

		if (request.Url.AbsolutePath.Contains("/tide-policy/find/"))
			return StubHandler.Json($$"""{"id":"policy","data":"{{Convert.ToBase64String([1, 2, 3])}}"}""");

		return new HttpResponseMessage(HttpStatusCode.NotFound);
	}
}
