# Allow-List the API Functions a Machine May Call

Linear: [424-58](https://linear.app/424fun/issue/424-58/allow-list-the-api-endpoints-a-machine-may-call)

Line numbers refer to the tree this plan was written against (`df7b49db5`). Paths are in `src/Platform/Storyteller/Api.Functions` unless noted. No code is changed by this document.

## Problem

What a machine may call is decided by exception. `CheckAccessTo*Async` admits a machine, and each function that must stay closed carries its own refusal: `EnsureUser`, `CheckUserAccessTo*Async` or `KeyValueAuthorization.CheckAdministratorAsync`. A new function without that line is open to machines. With `CheckAccessTo*Async` the compiler at least asks for a scope; a function that checks nothing is open to everybody who has any credentials. The mistake is silent: nothing in the build or in the tests asks "may a machine call this?".

The list of what is closed exists twice, in the OpenAPI code (`OperationAccess.UserOnly`) and in its tests, and it only describes the document. The runtime does not read it.

## Current State

- **The pipeline** (`src/Program.cs:52-59`): `ExceptionHandlingMiddleware`, `TransportSecurityMiddleware`, `MachineAuthenticationMiddleware`, `BearerAuthenticationMiddleware`, `ActorRestrictionMiddleware`. A machine is a request with `FunctionContextItemKeys.MachineIdentity` in `FunctionContext.Items`. `MachineAuthenticationMiddleware` sets it for an API key, a certificate or both, `BearerAuthenticationMiddleware` for client credentials and a federated token.
- **The refusal** (`src/Security/HttpRequestDataExtensions.cs:326`): `EnsureUser(machineMessage)` throws `AccessDeniedException`, which is `403 AccessDenied`, in every build. The checks for users only call it first. `CheckAccessTo*Async` need at least one `MachineScope` and test the stored machine, the credential policy, the annotation restriction and the scopes, in this order.
- **The functions.** The worker tells the host about 163 functions: 154 HTTP functions in `src/V1`, 4 HTTP functions of the OpenAPI extension (`DefaultOpenApiHttpTrigger`: `RenderSwaggerDocument`, `RenderOpenApiDocument`, `RenderSwaggerUI`, `RenderOAuth2Redirect`), and 5 that no request starts (three timers and two queue functions).

  | Group | Count | Today for a machine |
  | --- | --- | --- |
  | Needs a scope | 91 | `CheckAccessTo*Async`, directly or through a helper of the class |
  | Anonymous | 8 | Answers everybody: `GetCertificateAuthority`, `GetAuthConfiguration`, `GetAuthorizationServerMetadata`, `GetJsonWebKeySet`, `PostMachineToken`, `PostUserToken`, `GetBuild`, `GetClientsConfiguration` |
  | The machine's own certificate | 1 | `PostRenewCertificate` checks the identity and the certificate itself |
  | Users only | 54 | Refused in the first statement of the handler |

  Two of the first group refuse a machine for one value of a query parameter: `GetViews` with `discover=true` and `DeleteKeyValue` with `permanent=true`.
- **Own messages.** 18 of the 54 refuse with their own text, for example "Changing the project settings needs a user with the Administrator role.". Clients show it, the public documentation quotes it, and the CLI automation test of Testiny case 505 expects it.
- **The document.** `MachineSecurityRequirementDocumentFilter` gives an operation the machine credentials unless `OperationAccess.UserOnly` (`src/OpenApi/OperationAccess.cs:11`) lists it, so a forgotten operation is documented as open too.
- **Function metadata.** `FunctionTransactionNames` (`src/ErrorReporting/FunctionTransactionNames.cs`) already reads every `[Function]` method of the assembly by reflection, once.

## Decisions

1. **The marks follow today's behavior.** No function opens and no function closes. The change is that the default becomes "closed".
2. **The transfers stay open to machines.** The issue lists the export and import of a view and of key/values as "not open", "together with the split of machine scopes". That split is done since (424-57, 424-79) and decided otherwise: these functions need `Configuration.Transfer`, so a machine that was not created for transfers cannot use them, and 424-79 says they are allowed for machines in this list. The same split covers the other bulk operations of the issue's list.
3. **No scopes on the mark.** The issue offers it as an option. A second list of scopes next to `CheckAccessTo*Async` could only repeat it or contradict it. The check needs the stored machine, which the handler's check reads. An earlier check would also change the documented order of refusals (`401` for a machine the project does not know, then `AnnotationRestricted`, then the scopes).
4. **The checks of the handlers stay.** `EnsureUser` also checks that a user's token acts for a user, so it cannot go. It is the second line for machines.

## Proposed Changes

### 1. Two marks

In `src/Security/`, both for methods, exactly one on every HTTP function:

```csharp
// A machine may call the function. Grants nothing: the handler still checks the machine, its scopes and its restriction.
[MachineAllowed]

// The function refuses every machine. The text is for a function that says it in its own words.
[UserOnly]
[UserOnly(ChangingSettingsNeedsUser)]
```

`UserOnlyAttribute.DefaultMachineMessage` is "Only users may call this operation; machines cannot.", and `EnsureUser` uses the same constant. A function with its own text takes it from one `const` for the mark and the handler, so the two cannot differ.

Why a mark for closed functions, when closed is the default? It says that somebody decided, it carries the function's text, and the test can then tell "closed on purpose" from "forgotten".

The 91 functions with a scope, the 8 anonymous ones and the renewal of a certificate get `[MachineAllowed]`; the 54 get `[UserOnly]`. The anonymous ones need the mark because the middlewares authenticate whatever credentials a request brings: `sform account ca` sends its API key to `GetCertificateAuthority`, and it must still get the certificate.

### 2. `FunctionCallers`

`src/Security/FunctionCallers.cs`, read once from the `[Function]` methods of the assembly:

- `MayMachineCall(functionName)`: `true` only for a function marked `[MachineAllowed]` and not `[UserOnly]`, and for the four functions of the OpenAPI extension, listed by name because their assembly cannot carry the mark. They serve the same public document to everybody.
- `MachineRefusalOf(functionName)`: the text of `[UserOnly]`, or the default text, also for a function without a mark and for a name it does not know.

The scan for `[Function]` methods moves out of `FunctionTransactionNames` into one helper that both use.

### 3. `MachineAllowListMiddleware`

`src/Security/MachineAllowListMiddleware.cs`, directly after `BearerAuthenticationMiddleware` and before `ActorRestrictionMiddleware`:

- no `MachineIdentity` in the context: the request passes (users, delegated users, anonymous requests, timers and queues);
- a machine and an allowed function: passes;
- a machine and any other function: a warning in the log with the function, the method and the machine, then `AccessDeniedException`, which `ExceptionHandlingMiddleware` answers as `403` with `ErrorCode` `AccessDenied`. The handler does not run, and its arguments are not bound.

It runs in every build, as the other checks of machines. Status, code and text of the 54 functions stay what they are today.

The registration moves from `Program.cs` into `UseApiMiddlewares` (`src/ApiMiddlewares.cs`), so that a test runs the pipeline the API runs. A security middleware that somebody drops from `Program.cs` would otherwise leave every test green.

### 4. The OpenAPI document reads the marks

`OperationAccess.UserOnly` goes. `OperationAccess.Machines` takes its place: the operation ids of the functions marked `[MachineAllowed]`. `MachineSecurityRequirementDocumentFilter` adds the machine credentials only to these, so the document is closed by default too. The document itself does not change, so the SDKs are not generated again.

### 5. Tests

- **Every function is decided.** All HTTP functions the worker tells the host about (its generated metadata, so the functions of the extension are included) are marked or in the list of the extension. A function without a mark, with both marks, or a mark on a function that no request starts fails, with its name and what to do.
- **The marks are the expected ones.** The operations of `[MachineAllowed]` are exactly the machine, renewal and anonymous tables of `OpenApiExportTests`, those of `[UserOnly]` exactly its table for users only; `GetClientsConfiguration` is the only function outside the document. These tables stay a second, hand-written entry of the same fact, so opening a function to machines takes two edits.
- **The closed functions refuse.** Through the real pipeline and handlers of the tenant isolation tests, for a machine of every credential kind: each `[UserOnly]` function answers `403 AccessDenied` with its own text and no service is reached, with the middleware and, for the second line, also without it.
- **The middleware alone:** a function without a mark and an unknown name are refused; allowed functions, users, delegated users and timers pass; the log line; the `403` body.
- **The registration:** `UseApiMiddlewares` registers the middlewares in the documented order.

### 6. Documentation

- `docs/Platform/Storyteller/authentication.md`: a section on the allow-list (the marks, the default, what a new function needs, which checks of the handlers are essential and which are the second line), the paragraph on `OperationAccess`, "Routes for users only", and "401 and 403".
- Other pages that say where a machine is refused, where the change makes them wrong.

Essential checks that the allow-list does not replace: the scopes, the annotation restriction, the credential policy and the secret rights of a machine; `GetViews` with `discover=true`; `DeleteKeyValue` with `permanent=true`; and the identity and certificate checks of the renewal. `EnsureUser`, `CheckUserAccessTo*Async` and `CheckAdministratorAsync` in the 54 functions for users only are the second line for machines, and the only line for a user token that does not act for a user.

## Not in this change

- Narrowing what a machine may do today, for example the bulk writes. The scopes decide it.
- `Api.Web`, which knows no machine identity.
