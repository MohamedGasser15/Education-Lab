# Phase 7 API error and OTP capacity behavior

## Unhandled API errors

`ApiExceptionHandler` is registered before request middleware. Uncaught argument errors return 400, missing resources 404, access errors 403, and EF concurrency errors 409. Other uncaught errors return 500. The response is `application/problem+json` with a generic title and a trace ID; exception messages and stack traces are not included. Client-request cancellation is left to ASP.NET Core. Controller-returned responses, model-validation errors, authentication challenges, Stripe webhook responses, downloads, streaming, OAuth redirects, and SignalR responses retain their existing contracts.

The handler logs only the exception type, trace ID, and status code to avoid placing sensitive exception text in this log path. It does not classify all business errors; controllers and services still own their existing domain-specific responses.

## OTP security state

`OtpSecurityStore` holds OTPs, resend limits, and verification flags outside the shared response cache. Its default capacity is 100,000 combined entries. Insertions are serialized at the capacity boundary; expired entries are pruned, and a new key is rejected if capacity remains full. Existing live keys are not evicted to admit new keys. A denied resend reservation returns a localized failure. An OTP or verification-flag insertion at full capacity throws a generic availability exception, preserving fail-closed behavior. Tests use a capacity of two or three entries to verify pressure and concurrency without allocating the production-sized store.

This is an in-memory, single-instance store. Deployment restart clears state; multi-instance coordination is outside the current deployment model.

## External identity boundary

Google ID token verification now runs through `IGoogleTokenVerifier` in Application, with the Google SDK implementation and package in Infrastructure. The verifier receives the configured valid audiences and returns provider-independent identity fields. The Application service still checks verified email and applies its existing account and 2FA rules. Invalid Google tokens fail closed. Facebook verification uses the configured `IHttpClientFactory`; it no longer constructs an ad hoc client or logs the provider's raw error response.

The Application project no longer directly references `Microsoft.EntityFrameworkCore.SqlServer`. `DashboardService` now obtains its user aggregate and public user count through the existing repository query abstraction. The grouped aggregate remains one SQL-side query; dashboard and Phase 5 performance tests passed after the change. Other EF-specific query operations in Application remain for review.

## Client IP and geolocation

`IpService` reads the ASP.NET Core connection address and does not parse `X-Forwarded-For` itself. `ReverseProxy:KnownProxies` may list trusted proxy IP addresses; only then does forwarded-header middleware run, with one forwarded hop allowed. Without that configuration, a proxied deployment records the proxy address. Geolocation uses the [ipwho.is HTTPS API](https://ipwhois.io/documentation) with a two-second timeout and returns an unknown location if the lookup fails. Session device information comes from the request user agent rather than the server host name. The IP service no longer creates its own `HttpClient`.

## Endpoint inventory status

`PHASE7_ENDPOINT_INVENTORY.csv` was extracted from the locally published API's OpenAPI document: 244 operations across 210 paths (115 GET, 84 POST, 22 PUT, 22 DELETE, and 1 PATCH). It records declared methods, routes, request-body presence, and documented response codes. Authorization, ownership, and consumer behavior are explicitly marked pending source review; the OpenAPI document alone cannot establish those properties or actual runtime status behavior. Seventy-nine operations document only a 200 response, indicating a documentation gap rather than proof that they only return 200.

## Service size inventory

Source-line and approximate public-method counts at this stage: `EmailTemplateService` 3,055/21; `CourseService` 2,259/43; `PaymentService` 1,580/12; `NotificationService` 1,247/17; `UserService` 1,081/18; `SupportService` 484/13. These are preliminary static measures, not evidence of completed decomposition. Email templates are mostly long localized markup; payment and course services mix multiple workflows. Constructor dependency counts and responsibility-level refactoring remain to be completed before claiming an improvement.

## Shared support contracts

Six matching support HTTP DTOs, the enrollment DTO, the student-enrollment DTO, `ProfileDTO`, and `SocialLinksDTO`, plus nine Student DTOs, now live in `EduLab_Contracts`; API, Application, MVC, and tests reference the same types. The old copies were unchanged before the moves. The shared enrollment DTO includes the API's existing optional `CategoryEnglishName` property; MVC can now deserialize it while older JSON without the property remains valid. Serialization tests cover support messages, nested conversations, enrollment payloads, student-enrollment progress, and nested social links. Counting files with identical paths relative to the Application and MVC `DTOs` roots gives 58 overlaps before these moves and 44 after them. This is a narrower, reproducible metric than the historical reported 77 overlaps, whose matching rule was not supplied; it should not be silently equated with that count.

## Warning inventory and next remediation order

`PHASE7_WARNING_INVENTORY.csv` records every unique warning location from the latest full `--no-incremental` build with the pinned SDK, including project, code, source location, message, and repeated emission count. The current build has 1,040 unique locations and 2,080 emissions. Most are CS8618 across model and DTO types. Those require field-by-field required versus optional semantics and serialization checks; bulk empty-string initialization would conceal invalid input. Next are nullable returns and assignments, null arguments and mismatched interfaces, then obsolete APIs and test analyzers. Review generated code and intentional nullability tests separately before changing behavior. No warnings have been suppressed.
