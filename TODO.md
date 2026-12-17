# Before pushing `stdio`

Nothing on this branch is committed. Delete this file before the push.

## Must do

- [ ] **Example config files.** The two server `appsettings.json` and two client `tidecloak.json` files in `LockingUserDataWithTide` and `StandardResourceDelegation` now point at a different realm, including a new `enrollment_token` in both server files. The SDK work did not touch them. Revert them with `git checkout -- <file>`, or leave them out of the commit, unless this realm is meant to be the shared one.
- [ ] **Untracked `Examples/LockingUserDataWithTide/clients/`** (`browser-login-page.json`, `lock_backend.json`). This is not part of this work: leave it out, or add it to `.gitignore`.
- [ ] **Ork first.** Commit and push the four AOT changes in `~/project/ork`:
  - `Cryptide/Cryptide/Models/AOT.cs`
  - `Cryptide/Cryptide/Tools/JsonHelper.cs`
  - `Cryptide/Cryptide/Tools/Serialization.cs`
  - `Ork.Clients/Managers/BaseNetworkClientManager.cs`

  Core builds against that checkout. Without these changes it still builds, but it is not safe to publish as AOT.
- [ ] **Commits.** Moved files show up as a delete plus an add, so stage both sides together so git detects the rename. A possible split:
  1. Host-neutral code moved into Core
  2. Call context in place of `HttpContext`
  3. `AddAsgardCore` and the enrollment modes
  4. Unit tests
  5. AOT
- [ ] **Delete `TODO.md`.**

## Verify

- [ ] **Playwright suite** (`tests/aspnet`) against the local Tide stack. It has not run on this branch, and it is the only check of token validation, the approval filters, and locking and unlocking.
- [ ] **One example end to end** (e.g. `LockingUserDataWithTide`):
  - startup still waits for enrollment (the first attempt now runs in the hosted service's `StartAsync`, before Kestrel listens)
  - the certificate is collected once approved
  - locking and unlocking work
- [ ] **Fresh enrollment.** Collecting an approved certificate has only run against stand-ins. It needs a new enrollment token.
- [ ] **`dotnet pack`** on Core and on the ASP.NET project:
  - the ASP.NET package should still bundle Core and the Ork DLLs
  - Core's own package declares a dependency on an `Ork.Clients` package; this matters once Stdio depends on Core
- [ ] **Unit tests:** `dotnet test tests/unit/Tide.Asgard.Tests` (38 tests).
- [ ] **Read the doc diffs:** `README.md`, `USAGE.md`, `GETTING_STARTED.md`, `EXTENSION.md` and the `asgard-sdk` skill.

## Decide

- [ ] **Core `NOTICE` and `LICENSE.txt`.** Okta attribution was added because four Okta-headed files moved into Core. Check the wording.
- [ ] **`Tide.Asgard.AspNetCore/mTLS/AsgardCertificateLoader.cs`** has no callers. Delete it or keep it.
- [ ] **AOT warnings as errors.** Core reports `IL2026`, `IL3050` and `IL2091` as warnings. Making them errors in `Tide.Asgard.Core.csproj` would stop a regression from building.
- [ ] **`TidecloakPolicyProvider` token.** The provider keeps its token in a field, so a provider an app registers itself holds a different token from the cache's. This branch does not change that.
