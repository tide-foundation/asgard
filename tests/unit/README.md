# Asgard unit tests

```bash
dotnet test tests/unit/Tide.Asgard.Tests
```

They need nothing running: no Tide stack, no TideCloak, no network beyond localhost. TideCloak and the other
resources are stand-ins inside the tests.

| Tests | What they hold in place |
|---|---|
| `TokenExchangeTests` | What an exchange sends to TideCloak, what it caches, and the calls it refuses |
| `PolicyTokenTests` | Which token policies are read with, for a DPoP-bound and for an mTLS-bound call |
| `ResourceClientTests` | Calling another resource: the token sent, the headers forwarded, the delegation challenge answered |
| `HttpCallContextTests` | How ASP.NET reads the call from the http request |
| `EnrollmentAtStartupTests` | What a host has of its mTLS identity once it has started, and what it asks TideCloak for |
| `RegistrationTests` | That registering Asgard, from Core and from ASP.NET, leaves nothing unresolved |
| `TidecloakAdapterTests` | Reading the adapter config, and the key the token caches are kept under |

All but `HttpCallContextTests` and one registration test run Asgard the way a host that is not ASP.NET does: through
`AddAsgardCore`, around a call that did not arrive over http (`Support/AsgardTestHost.cs`).

What they do not cover is anything that needs a real TideCloak or the ORKs - token validation, the approval filters,
collecting a signed certificate, locking and unlocking. The [Playwright tests](../aspnet/README.md) cover those.
