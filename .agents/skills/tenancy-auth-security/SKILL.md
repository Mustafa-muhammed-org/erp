---
name: tenancy-auth-security
description: Use for anything touching login, JWT tokens, passwords, tenants and tenant isolation, roles and permissions, impersonation, public/anonymous endpoints, CORS, rate limiting, secrets and API keys, licensing keys, or manager PIN overrides — in the backend, dashboard, Flutter app or desktop host. Lists the open critical findings (S1–S7), the correct patterns, and the order in which to fix them.
---

# Tenancy, authentication and security

This is the most dangerous area of the codebase. Several open findings let an anonymous visitor act as any tenant. Treat every change here as high risk: plan first, get confirmation, verify with an attacker's mindset.

## Ground truth — how it works today

**Login** — `POST /api/v1/auth/login` in `backend/Controllers/AuthController.cs` (~1,460 lines). Identifier format `user@slug`. Order of checks: special case `superadmin` → database user → search across all tenants → **hardcoded demo accounts** (`admin@m` / `admin123`, …) that issue real tokens.

**Passwords** — `backend/Services/PasswordHasher.cs`: `Hash()` is unsalted SHA-256; `Verify()` first compares the plain text to the stored value, then SHA-256, then ASP.NET Identity PBKDF2 (`AQAAAA…`).

**Tokens** — HS256 JWT, 8 hours, signing key is a **string literal in `Program.cs`**, issuer/audience not validated. Claims include `tenant_id`, `tenant_slug`, role, `permissions`.

**Tenant resolution** — `backend/Services/TenantProvider.cs`: JWT claim, else header `X-Tenant-Id`, else header `X-Tenant-Slug` (through a static slug map). `IsPlatformSuperAdmin` is true if the role claim says so **or the request has header `X-Platform-SuperAdmin: true`**. The EF global query filter returns all tenants' rows when `IsPlatformSuperAdmin` is true.

**Dashboard** — `web-dashboard/src/lib/api-client.ts` stores the token under four `localStorage` keys and sends `X-Tenant-Slug`, `X-Tenant-Id` and, for platform admins, `X-Platform-SuperAdmin: true` on every request. `LoginView.tsx` falls back to local login on server errors, and `superadmin` / `123` always works offline (commit `07a4f2f`).

**Permissions** — keys in `backend/Domain/Constants/Permissions.cs`; `[HasPermission]` filter in `backend/Authorization/PermissionFilter.cs`; `SuperAdmin` and `PlatformSuperAdmin` bypass all checks. Dashboard mirror: `web-dashboard/src/hooks/usePermissions.ts` (UI only, not security).

## Open critical findings (`docs/SYSTEM_AUDIT_AND_ROADMAP.md` §2.1–2.2)

| ID | Problem | Where |
|---|---|---|
| S1 | `impersonate` endpoint without `[Authorize]` returns a SuperAdmin token for any tenant | `AuthController` |
| S2 | Tenant and platform-admin status taken from request headers | `TenantProvider` |
| S3 | JWT signing key committed in source | `Program.cs` |
| S4 | Many controllers have no `[Authorize]` and there is no fallback policy | Treasury, Finance, Invoices, PosTerminal, PurchaseBills, Suppliers, Warehouses, Installments, Employees, CompanySettings, SuperAdminTenants, … |
| S5 | `superadmin` / `123` seeded and reset at startup | `AuthController`, `Program.cs` |
| S6 | Create user without permission check; any role assignable, including `PlatformSuperAdmin` | `UsersController` |
| S7 | Local login on any server error; `123` always works for superadmin | `LoginView.tsx` |
| — | Demo accounts in code; unsalted hashing; plan change protected only by the spoofable header; license private key in git (`desktop-host/tools/LicenseGenerator/keys/`); 5-digit loyalty code usable as a redemption token without rate limit; fixed manager PINs `1234`/`9999`/`8899` in backend, dashboard and Flutter; mass assignment on Warehouses/Products POST; tenant-less barcode cache key | §2.2 |
| — | CORS `AllowAll`; no rate limiting or lockout; Swagger in production; anonymous `/api/config/status` shows parts of the Gemini key; Electron `webSecurity: false` | §2.2 |

**Never write new code that depends on any of these behaviors.** For example, do not send `X-Platform-SuperAdmin` from a new screen, and do not add a new anonymous endpoint "like the others".

## Rules

1. **Identity comes only from the validated token.** Tenant id, user id, role and permissions are read from claims. Headers, query strings and bodies are never trusted for identity or tenant.
2. **Authenticated by default.** New controllers: class-level `[Authorize]`. Public endpoints are rare, named in the report, rate-limited, and never return or change tenant data without a strong secret.
3. **Server-side permissions.** Every mutation has `[HasPermission(...)]`. Hiding a button is not authorization.
4. **No privilege escalation.** A user can only assign roles/permissions that are a subset of their own and can never change their own role. Only platform admins (verified by claim) touch other tenants.
5. **Cross-tenant access returns 404**, not 403, so ids of other tenants cannot be probed.
6. **No credentials in code.** No demo accounts, default passwords, fixed PINs, signing keys, API keys, private keys or connection strings with passwords — not in code, seeds, scripts, tests, docs or `docker-compose.yml`. Configuration and environment variables only. The app must **fail to start** if a required secret is missing; never fall back to a built-in value.
7. **Passwords:** hash with ASP.NET Core Identity `PasswordHasher<TUser>` (PBKDF2, salted). On successful login with a legacy SHA-256 hash, rehash and save. Never compare plain text. Minimum length enforced on the server.
8. **Manager override:** the PIN is per user, stored hashed, verified on the server, rate-limited, and produces a single-use approval token bound to the specific action and amount. Fixed PINs and client-side PIN checks are forbidden.
9. **Never log** passwords, tokens, PINs, full API keys or full card/phone numbers.
10. **Audit** login, failed login, impersonation, role/permission changes, plan changes and password resets with `IAuditLogService`.

## Correct patterns

```csharp
// Program.cs — signing key from configuration, required
var jwtKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:SigningKey is missing or shorter than 32 bytes.");
```
```csharp
// Tenant from the token only
var tenantClaim = httpContext.User.FindFirst("tenant_id")?.Value;
return Guid.TryParse(tenantClaim, out var id) ? id : null;   // no header fallback
```
```csharp
// Platform admin from the role claim only
return httpContext.User.IsInRole("PlatformSuperAdmin");
```
```csharp
// Fallback policy: everything requires auth unless [AllowAnonymous]
builder.Services.AddAuthorization(o =>
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
```

## Fixing the findings — order and coupling

These fixes break things that depend on the insecure behavior. Fix in this order, one finding per change, and test the dashboard after each:

1. **S3** key to configuration (rotates all tokens — users log in again).
2. **S1** remove/secure impersonation (platform-admin claim + audit + short-lived token).
3. **S2 together with the dashboard**: remove header fallbacks in `TenantProvider` **and** stop sending `X-Tenant-*` / `X-Platform-SuperAdmin` in `api-client.ts` in the same change. Verify every screen still loads with a token that carries `tenant_id`.
4. **S4** fallback policy + `[Authorize]`; then add `[HasPermission]` per action.
5. **S5 / demo accounts / S7**: remove seeded credentials and local login. The first platform admin is created by a one-time, documented command with a password from the environment.
6. **S6** role assignment rules.
7. Password hashing upgrade, rate limiting, CORS origins from configuration, Swagger off in production.

For each fix, verify the attack no longer works (e.g. `curl -H "X-Platform-SuperAdmin: true" …` without a token returns 401) **and** that normal users still work.

## Verification checklist for any change in this area

- [ ] No token → 401 on every endpoint you touched.
- [ ] Token of tenant B on tenant A's record → 404.
- [ ] Spoofed headers (`X-Tenant-Id`, `X-Tenant-Slug`, `X-Platform-SuperAdmin`) change nothing.
- [ ] A cashier cannot call admin endpoints (403 with `errorCode`).
- [ ] No secret appears in the diff (`git diff | grep -iE "password|secret|key|token|pin"` and review every hit).
- [ ] Normal login still works for an existing user.
