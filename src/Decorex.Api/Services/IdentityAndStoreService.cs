using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class IdentityAndStoreService
{
    public const int FixedPaymentHoldMinutes = 15; // Gate S C44: Dev-fixed technical constant
    private const int OtpTtlMinutes = 10;
    private const int OtpResendCooldownSeconds = 60;
    private static readonly string[] MandatoryRegistrationPolicySlugs = { "terms-of-service", "privacy-policy" };

    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly JwtTokenService _jwt;
    private readonly IEmailSender _email;
    private readonly IHostEnvironment _env;
    private readonly IDataProtector _mfaProtector;
    private readonly IDataProtector _otpDeliveryProtector;
    private readonly IDataProtector _inviteDeliveryProtector;
    private readonly IDataProtector _passwordResetGrantProtector;
    private readonly ActiveHubConnectionRegistry _hubRegistry;
    private readonly byte[] _otpHmacKey;
    private readonly IConfiguration _configuration;

    public IdentityAndStoreService(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        JwtTokenService jwt,
        IEmailSender email,
        IHostEnvironment env,
        IDataProtectionProvider dataProtection,
        ActiveHubConnectionRegistry hubRegistry,
        IConfiguration config)
    {
        _db = db;
        _configuration = config;
        _userManager = userManager;
        _signInManager = signInManager;
        _jwt = jwt;
        _email = email;
        _env = env;
        _mfaProtector = dataProtection.CreateProtector("Decorex.MfaSecret.v1");
        _otpDeliveryProtector = dataProtection.CreateProtector(OtpDeliveryPayload.ProtectorPurpose);
        _inviteDeliveryProtector = dataProtection.CreateProtector(InvitationDeliveryPayload.ProtectorPurpose);
        _passwordResetGrantProtector = dataProtection.CreateProtector("Decorex.PasswordResetOtpGrant.v1");
        _hubRegistry = hubRegistry;
        var keyMaterial = config["Jwt:SigningKey"];
        if (string.IsNullOrWhiteSpace(keyMaterial)) keyMaterial = "decorex-dev-fallback-hmac-key-only";
        _otpHmacKey = SHA256.HashData(Encoding.UTF8.GetBytes($"{keyMaterial}:otp-hmac-v1"));
    }

    // Strictly return simulated dev tokens ONLY in Development with simulated email adapter (never Staging/Production!)
    private bool CanExposeSimulatedDevSecret => _env.IsDevelopment() && _email.IsSimulated;

    public async Task<RegisterCustomerResponse> RegisterCustomerAsync(RegisterCustomerRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim();
        var existing = await _userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            throw new DomainException("EMAIL_ALREADY_REGISTERED", "An account with this email already exists.", StatusCodes.Status409Conflict);
        }

        // Fail-closed mandatory registration policy check (C20 / G01 / Dot Review #2 & #4)
        var allRequiredDocs = await _db.PolicyDocuments
            .Include(d => d.Versions)
            .Where(d => d.RequiredForRegistration || MandatoryRegistrationPolicySlugs.Contains(d.Slug))
            .OrderBy(d => d.Slug)
            .ToListAsync(ct);

        foreach (var slug in MandatoryRegistrationPolicySlugs)
        {
            var doc = allRequiredDocs.FirstOrDefault(d => string.Equals(d.Slug, slug, StringComparison.OrdinalIgnoreCase));
            if (doc is null || doc.PublishedVersionNumber <= 0 || !doc.Versions.Any(v => v.VersionNumber == doc.PublishedVersionNumber && v.IsPublished))
            {
                throw new DomainException(
                    "MANDATORY_POLICY_UNAVAILABLE",
                    $"Registration is temporarily unavailable because mandatory policy '{slug}' has no published version.",
                    StatusCodes.Status503ServiceUnavailable);
            }
        }

        var requiredDocs = allRequiredDocs.Where(d => d.RequiredForRegistration || MandatoryRegistrationPolicySlugs.Contains(d.Slug)).ToList();
        var acceptedMap = (req.AcceptedPolicies ?? Array.Empty<AcceptedPolicyInput>())
            .GroupBy(x => x.Slug.Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First().VersionNumber);

        var matchedVersions = new List<(PolicyDocument Doc, PolicyVersion Version)>();
        foreach (var doc in requiredDocs)
        {
            if (doc.PublishedVersionNumber <= 0)
            {
                throw new DomainException(
                    "MANDATORY_POLICY_UNAVAILABLE",
                    $"Registration is temporarily unavailable because required policy '{doc.Slug}' is not published.",
                    StatusCodes.Status503ServiceUnavailable);
            }

            if (!acceptedMap.TryGetValue(doc.Slug.ToLowerInvariant(), out var acceptedVersion))
            {
                throw new DomainException(
                    "POLICY_ACCEPTANCE_REQUIRED",
                    $"You must accept the current version of '{doc.Slug}' (v{doc.PublishedVersionNumber}) to register.",
                    StatusCodes.Status400BadRequest);
            }

            if (acceptedVersion != doc.PublishedVersionNumber)
            {
                throw new DomainException(
                    "POLICY_VERSION_CHANGED",
                    $"Policy '{doc.Slug}' has been updated to v{doc.PublishedVersionNumber}; please review and accept the latest version.",
                    StatusCodes.Status409Conflict);
            }

            var ver = doc.Versions.FirstOrDefault(v => v.VersionNumber == doc.PublishedVersionNumber && v.IsPublished)
                ?? throw new DomainException("MANDATORY_POLICY_UNAVAILABLE", $"Published version v{doc.PublishedVersionNumber} for '{doc.Slug}' is missing.", StatusCodes.Status503ServiceUnavailable);
            matchedVersions.Add((doc, ver));
        }

        var lang = req.PreferredLanguage == "en" ? "en" : "vi";
        var now = DateTimeOffset.UtcNow;
        var rawOtp = GenerateNumericOtp();
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        ApplicationUser user;
        EmailVerificationToken otpEntity;

        // Atomic transaction: user + role + policy acceptances + keyed-HMAC OTP + outbox committed together!
        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            // Policy pointer cannot change between acceptance and creating the account.
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
            foreach (var (doc, version) in matchedVersions)
            {
                if (!await _db.PolicyDocuments.AsNoTracking().AnyAsync(d => d.Id == doc.Id && d.PublishedVersionNumber == version.VersionNumber, ct))
                    throw new DomainException("POLICY_VERSION_CHANGED", "Review the newly effective policy before registration.", StatusCodes.Status409Conflict);
            }
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = false,
                FullName = req.FullName.Trim(),
                PreferredLanguage = lang,
                IsActive = true,
                OnboardingCompleted = false
            };

            var result = await _userManager.CreateAsync(user, req.Password);
            if (!result.Succeeded)
            {
                await tx.RollbackAsync(ct);
                throw new DomainException("REGISTRATION_FAILED", string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            await _userManager.AddToRoleAsync(user, AppRoles.Customer);

            foreach (var (doc, ver) in matchedVersions)
            {
                var hash = string.IsNullOrWhiteSpace(ver.ContentHashSha256)
                    ? CoreBootstrapSeeder.ComputePolicyHash(ver.TitleVi, ver.TitleEn, ver.ContentVi, ver.ContentEn)
                    : ver.ContentHashSha256;
                _db.PolicyAcceptanceRecords.Add(new PolicyAcceptanceRecord
                {
                    UserId = user.Id,
                    PolicyDocumentId = doc.Id,
                    PolicyVersionId = ver.Id,
                    PolicySlug = doc.Slug,
                    VersionNumber = ver.VersionNumber,
                    ContentHashSha256 = hash,
                    Language = lang,
                    Context = "Registration",
                    AcceptedAtUtc = now
                });
            }

            otpEntity = new EmailVerificationToken
            {
                UserId = user.Id,
                Email = email,
                CodeSalt = salt,
                CodeHash = ComputeKeyedOtpHmac(rawOtp, salt),
                ExpiresAtUtc = now.AddMinutes(OtpTtlMinutes),
                LastSentAtUtc = now
            };
            _db.EmailVerificationTokens.Add(otpEntity);

            StageOtpDelivery(otpEntity, rawOtp);

            await RecordAuditAsync(user.Id, AppRoles.Customer, "User", user.Id, "RegisterCustomer",
                new { user.Email, AcceptedPolicies = matchedVersions.Select(x => $"{x.Doc.Slug}:v{x.Version.VersionNumber}") }, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        // Delivery is exclusively via the durable outbox; no duplicate direct SMTP path.
        return new RegisterCustomerResponse(
            user.Id,
            email,
            EmailVerificationRequired: true,
            OtpExpiresAtUtc: otpEntity.ExpiresAtUtc,
            DevVerificationOtp: CanExposeSimulatedDevSecret ? rawOtp : null);
    }

    public async Task<AuthResponse> VerifyEmailAsync(VerifyEmailRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email)
            ?? throw new DomainException("INVALID_OTP", "Verification code is invalid or expired.", StatusCodes.Status400BadRequest);

        if (!user.IsActive)
        {
            throw new DomainException("ACCOUNT_INACTIVE", "This account is inactive or locked.", StatusCodes.Status403Forbidden);
        }
        if (user.EmailConfirmed)
        {
            throw new DomainException("EMAIL_ALREADY_VERIFIED", "Email is already verified.", StatusCodes.Status409Conflict);
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        // Transaction-scoped advisory lock per user to enforce atomic single-use OTP consumption & attempt counting
        var lockKey = ComputeAdvisoryLockKey($"otp-verify:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

        var token = await _db.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.Purpose == "Registration" && t.ConsumedAtUtc == null)
            .OrderByDescending(t => t.CreatedAtUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("INVALID_OTP", "No active verification code found. Please request a new code.", StatusCodes.Status400BadRequest);

        var now = DateTimeOffset.UtcNow;
        if (token.ExpiresAtUtc < now)
        {
            throw new DomainException("OTP_EXPIRED", "Verification code has expired. Please request a new code.", StatusCodes.Status400BadRequest);
        }

        if (token.AttemptCount >= token.MaxAttempts)
        {
            throw new DomainException("OTP_MAX_ATTEMPTS_EXCEEDED", "Maximum verification attempts exceeded. Please request a new code.", StatusCodes.Status429TooManyRequests);
        }

        var providedHash = ComputeKeyedOtpHmac(req.Code.Trim(), token.CodeSalt);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token.CodeHash), Encoding.ASCII.GetBytes(providedHash)))
        {
            token.AttemptCount += 1;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new DomainException("INVALID_OTP", "Verification code is incorrect.", StatusCodes.Status400BadRequest);
        }

        token.ConsumedAtUtc = now;
        user.EmailConfirmed = true;
        await _userManager.UpdateAsync(user);
        await RecordAuditAsync(user.Id, AppRoles.Customer, "User", user.Id, "VerifyEmail", new { user.Email }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var roles = await _userManager.GetRolesAsync(user);
        var session = await CreateUserSessionAsync(user.Id, req.IssueCookie ? "Cookie+Jwt" : "Jwt", "WebClient", ct);
        if (req.IssueCookie)
        {
            await SignInWithSessionClaimsAsync(user, session.Id);
        }
        var (jwt, expiresAt) = _jwt.CreateToken(user, roles, session.Id);
        return new AuthResponse(jwt, expiresAt, ToProfile(user, roles));
    }

    public async Task<ResendVerificationResponse> ResendVerificationOtpAsync(ResendVerificationRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive || user.EmailConfirmed)
        {
            // Non-enumerating generic response
            return new ResendVerificationResponse(true, null, null, null);
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var lockKey = ComputeAdvisoryLockKey($"otp-verify:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
        await _db.Entry(user).ReloadAsync(ct);
        if (user.EmailConfirmed || !user.IsActive) return new ResendVerificationResponse(true, null, null, null);
        var now = DateTimeOffset.UtcNow;
        var latest = await _db.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.Purpose == "Registration" && t.ConsumedAtUtc == null)
            .OrderByDescending(t => t.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (latest is not null)
        {
            var nextAllowed = latest.LastSentAtUtc.AddSeconds(OtpResendCooldownSeconds);
            if (nextAllowed > now)
            {
                throw new DomainException(
                    "OTP_RESEND_COOLDOWN",
                    $"Please wait {(int)Math.Ceiling((nextAllowed - now).TotalSeconds)} seconds before requesting another code.",
                    StatusCodes.Status429TooManyRequests);
            }
            latest.ConsumedAtUtc = now;
        }

        var rawOtp = GenerateNumericOtp();
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var next = new EmailVerificationToken
        {
            UserId = user.Id,
            Email = email,
            CodeSalt = salt,
            CodeHash = ComputeKeyedOtpHmac(rawOtp, salt),
            ExpiresAtUtc = now.AddMinutes(OtpTtlMinutes),
            LastSentAtUtc = now
        };
        _db.EmailVerificationTokens.Add(next);
        StageOtpDelivery(next, rawOtp);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ResendVerificationResponse(true, next.ExpiresAtUtc, next.LastSentAtUtc.AddSeconds(OtpResendCooldownSeconds), CanExposeSimulatedDevSecret ? rawOtp : null);
    }

    private const string PasswordResetOtpPurpose = "PasswordReset";
    private sealed record PasswordResetOtpGrant(Guid ChallengeId, string UserId, string Email, string IdentityToken, DateTimeOffset ExpiresAtUtc);
    private static DomainException InvalidPasswordResetOtp() => new("INVALID_OTP", "Verification code is invalid or expired.", StatusCodes.Status400BadRequest);
    private static DomainException InvalidPasswordResetGrant() => new("INVALID_RESET_TOKEN", "Invalid or expired password reset request.", StatusCodes.Status400BadRequest);

    public async Task<RequestPasswordResetOtpResponse> RequestPasswordResetOtpAsync(RequestPasswordResetOtpRequest req, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Identical response shape and public times whether an account exists, is inactive, or is cooling down.
        var generic = new RequestPasswordResetOtpResponse(true, now.AddMinutes(OtpTtlMinutes), now.AddSeconds(OtpResendCooldownSeconds));
        var user = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(user.Email)) return generic;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        await _db.Entry(user).ReloadAsync(ct);
        if (!user.IsActive || !string.Equals(user.Email, req.Email.Trim(), StringComparison.OrdinalIgnoreCase)) return generic;
        var latest = await _db.EmailVerificationTokens.Where(t => t.UserId == user.Id && t.Purpose == PasswordResetOtpPurpose)
            .OrderByDescending(t => t.CreatedAtUtc).ThenByDescending(t => t.Id).FirstOrDefaultAsync(ct);
        if (latest is not null && latest.LastSentAtUtc.AddSeconds(OtpResendCooldownSeconds) > now) return generic;
        var pending = await _db.EmailVerificationTokens.Where(t => t.UserId == user.Id && t.Purpose == PasswordResetOtpPurpose && t.ConsumedAtUtc == null).ToListAsync(ct);
        foreach (var old in pending) old.ConsumedAtUtc = now;
        var raw = GenerateNumericOtp();
        // Do not accidentally re-issue the exact numeric value being invalidated.
        while (latest is not null && string.Equals(latest.CodeHash, ComputeKeyedOtpHmac(raw, $"{latest.CodeSalt}:{user.SecurityStamp}"), StringComparison.Ordinal))
            raw = GenerateNumericOtp();
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var challenge = new EmailVerificationToken { UserId = user.Id, Email = user.Email!, Purpose = PasswordResetOtpPurpose,
            CodeSalt = salt, CodeHash = ComputeKeyedOtpHmac(raw, $"{salt}:{user.SecurityStamp}"), ExpiresAtUtc = generic.OtpExpiresAtUtc, LastSentAtUtc = now, CreatedAtUtc = now };
        _db.EmailVerificationTokens.Add(challenge);
        StageOtpDelivery(challenge, raw);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return generic with { DevOtp = CanExposeSimulatedDevSecret ? raw : null };
    }

    public async Task<VerifyPasswordResetOtpResponse> VerifyPasswordResetOtpAsync(VerifyPasswordResetOtpRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (user is null || !user.IsActive) throw InvalidPasswordResetOtp();
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        await _db.Entry(user).ReloadAsync(ct);
        if (!user.IsActive || !string.Equals(user.Email, req.Email.Trim(), StringComparison.OrdinalIgnoreCase)) throw InvalidPasswordResetOtp();
        var now = DateTimeOffset.UtcNow;
        var challenge = await _db.EmailVerificationTokens.Where(t => t.UserId == user.Id && t.Purpose == PasswordResetOtpPurpose)
            .OrderByDescending(t => t.CreatedAtUtc).ThenByDescending(t => t.Id).FirstOrDefaultAsync(ct);
        if (challenge is null || challenge.ConsumedAtUtc.HasValue || challenge.ExpiresAtUtc <= now ||
            challenge.AttemptCount >= challenge.MaxAttempts || !string.Equals(challenge.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            throw InvalidPasswordResetOtp();
        var supplied = ComputeKeyedOtpHmac(req.Code, $"{challenge.CodeSalt}:{user.SecurityStamp}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(challenge.CodeHash), Encoding.ASCII.GetBytes(supplied)))
        {
            challenge.AttemptCount++;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw InvalidPasswordResetOtp();
        }
        // OTP is consumed before issuing a separate, short-lived, account-bound reset grant.
        challenge.ConsumedAtUtc = now;
        var expires = now.AddMinutes(5);
        var identityToken = await _userManager.GeneratePasswordResetTokenAsync(user);
        var grant = _passwordResetGrantProtector.Protect(JsonSerializer.Serialize(new PasswordResetOtpGrant(
            challenge.Id, user.Id, user.Email!, identityToken, expires)));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VerifyPasswordResetOtpResponse(grant, expires);
    }

    public async Task CompletePasswordResetOtpAsync(CompletePasswordResetOtpRequest req, CancellationToken ct)
    {
        PasswordResetOtpGrant? grant;
        try { grant = JsonSerializer.Deserialize<PasswordResetOtpGrant>(_passwordResetGrantProtector.Unprotect(req.ResetToken)); }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException) { throw InvalidPasswordResetGrant(); }
        var now = DateTimeOffset.UtcNow;
        if (grant is null || grant.ExpiresAtUtc <= now || !string.Equals(grant.Email, req.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            throw InvalidPasswordResetGrant();
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{grant.UserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var user = await _userManager.FindByIdAsync(grant.UserId);
        if (user is null || !user.IsActive || !string.Equals(user.Email, grant.Email, StringComparison.OrdinalIgnoreCase) ||
            grant.ExpiresAtUtc <= DateTimeOffset.UtcNow) throw InvalidPasswordResetGrant();
        var latest = await _db.EmailVerificationTokens.Where(t => t.UserId == user.Id && t.Purpose == PasswordResetOtpPurpose)
            .OrderByDescending(t => t.CreatedAtUtc).ThenByDescending(t => t.Id).FirstOrDefaultAsync(ct);
        if (latest is null || latest.Id != grant.ChallengeId || !latest.ConsumedAtUtc.HasValue ||
            !await _userManager.VerifyUserTokenAsync(user, _userManager.Options.Tokens.PasswordResetTokenProvider, "ResetPassword", grant.IdentityToken))
            throw InvalidPasswordResetGrant();
        var result = await _userManager.ResetPasswordAsync(user, grant.IdentityToken, req.NewPassword);
        if (!result.Succeeded)
            throw new DomainException("PASSWORD_RESET_FAILED", string.Join("; ", result.Errors.Select(e => e.Description)), StatusCodes.Status400BadRequest);
        var active = await _db.UserSessions.Where(s => s.UserId == user.Id && !s.IsRevoked).ToListAsync(ct);
        foreach (var session in active) { session.IsRevoked = true; session.RevokedAtUtc = DateTimeOffset.UtcNow; }
        await RecordAuditAsync(user.Id, "Authenticated", "User", user.Id, "PasswordResetOtpCompleted", new { ChallengeId = latest.Id }, ct);
        await CommerceNotifications.ToAccountAsync(_db, user.Id, null, "N02", $"password-reset:{latest.Id:N}",
            "AccountSecurity", user.Id, "/account/security", "Mật khẩu tài khoản đã được đặt lại", "Account password reset", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortUser(user.Id);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (user is null || !user.IsActive)
        {
            throw new DomainException("INVALID_CREDENTIALS", "Invalid email or password, or account is locked.", StatusCodes.Status401Unauthorized);
        }

        var check = await _signInManager.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            throw new DomainException("INVALID_CREDENTIALS", "Invalid email or password.", StatusCodes.Status401Unauthorized);
        }

        if (!user.EmailConfirmed)
        {
            throw new DomainException("EMAIL_NOT_VERIFIED", "Please verify your email address with the 6-digit OTP before signing in.", StatusCodes.Status403Forbidden);
        }

        if (user.MfaEnabled)
        {
            var mfaValid = false;
            if (!string.IsNullOrWhiteSpace(req.TotpCode))
            {
                var secret = UnprotectMfaSecret(user.MfaSecretProtected);
                mfaValid = !string.IsNullOrWhiteSpace(secret) && TotpHelper.VerifyCode(secret, req.TotpCode);
            }
            else if (!string.IsNullOrWhiteSpace(req.RecoveryCode))
            {
                mfaValid = await TryConsumeRecoveryCodeAsync(user, req.RecoveryCode);
            }

            if (!mfaValid)
            {
                throw new DomainException("MFA_REQUIRED", "A valid 6-digit TOTP authenticator code or one-time recovery code is required.", StatusCodes.Status401Unauthorized);
            }
        }

        var roles = await _userManager.GetRolesAsync(user);
        var session = await CreateUserSessionAsync(user.Id, req.IssueCookie ? "Cookie+Jwt" : "Jwt", "WebClient", ct);
        if (req.IssueCookie)
        {
            await SignInWithSessionClaimsAsync(user, session.Id);
        }
        var (token, expiresAt) = _jwt.CreateToken(user, roles, session.Id);
        return new AuthResponse(token, expiresAt, ToProfile(user, roles));
    }

    private Task SignInWithSessionClaimsAsync(ApplicationUser user, Guid sessionId) =>
        _signInManager.SignInWithClaimsAsync(user, isPersistent: false, new[]
        {
            new Claim("sid", sessionId.ToString("N")),
            new Claim("security_stamp", user.SecurityStamp ?? string.Empty)
        });

    public async Task LogoutAsync(string? userId = null, Guid? currentSessionId = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(userId) && currentSessionId.HasValue)
        {
            var session = await _db.UserSessions.FirstOrDefaultAsync(
                s => s.Id == currentSessionId.Value && s.UserId == userId && !s.IsRevoked, ct);
            if (session is not null)
            {
                session.IsRevoked = true;
                session.RevokedAtUtc = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
            _hubRegistry.AbortSession(userId, currentSessionId.Value);
        }
        await _signInManager.SignOutAsync();
    }

    // --- P0 #4: Per-Device Sessions, Email Change, Account Closure & Privileged Integration Capability ---
    private async Task<UserSession> CreateUserSessionAsync(string userId, string authMethod, string deviceLabel, CancellationToken ct)
    {
        var session = new UserSession
        {
            UserId = userId,
            AuthMethod = authMethod,
            DeviceLabel = deviceLabel,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(8)
        };
        _db.UserSessions.Add(session);
        await _db.SaveChangesAsync(ct);
        return session;
    }

    public async Task<IReadOnlyList<UserSessionDto>> ListUserSessionsAsync(string userId, Guid? currentSessionId, CancellationToken ct)
    {
        var list = await _db.UserSessions
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .Take(50)
            .ToListAsync(ct);

        return list.Select(s => new UserSessionDto(
            s.Id, s.DeviceLabel, s.AuthMethod,
            IsCurrent: currentSessionId.HasValue && s.Id == currentSessionId.Value,
            s.IsRevoked, s.CreatedAtUtc, s.ExpiresAtUtc, s.RevokedAtUtc)).ToList();
    }

    public async Task RevokeUserSessionAsync(string userId, Guid sessionId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{userId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
            ?? throw new KeyNotFoundException("Session not found.");
        if (session.IsRevoked) return;
        session.IsRevoked = true;
        session.RevokedAtUtc = DateTimeOffset.UtcNow;
        await RecordAuditAsync(userId, "Authenticated", "UserSession", session.Id.ToString(), "RevokeSession", new { session.Id }, ct);
        await CommerceNotifications.ToAccountAsync(_db, userId, null, "N02", $"session:{session.Id}:revoked", "AccountSecurity", userId,
            "/account/security", "Phiên đăng nhập đã được thu hồi", "Session revoked", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortSession(userId, sessionId);
    }

    public async Task RevokeAllUserSessionsAsync(string userId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{userId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var active = await _db.UserSessions.Where(s => s.UserId == userId && !s.IsRevoked).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var s in active)
        {
            s.IsRevoked = true;
            s.RevokedAtUtc = now;
        }
        await _userManager.UpdateSecurityStampAsync(user);
        await RecordAuditAsync(userId, "Authenticated", "User", userId, "RevokeAllSessions", new { RevokedCount = active.Count }, ct);
        await CommerceNotifications.ToAccountAsync(_db, userId, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", userId,
            "/account/security", "Các phiên đăng nhập đã được thu hồi", "All sessions revoked", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await _signInManager.SignOutAsync();
        _hubRegistry.AbortUser(userId);
    }

    public async Task<RequestEmailChangeResponse> RequestEmailChangeAsync(string userId, RequestEmailChangeRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        if (!await _userManager.CheckPasswordAsync(user, req.CurrentPassword))
            throw new DomainException("INVALID_PASSWORD", "Current password is incorrect.", StatusCodes.Status401Unauthorized);

        if (user.MfaEnabled)
        {
            var secret = UnprotectMfaSecret(user.MfaSecretProtected);
            if (string.IsNullOrWhiteSpace(req.TotpCode) || string.IsNullOrWhiteSpace(secret) || !TotpHelper.VerifyCode(secret, req.TotpCode))
                throw new DomainException("MFA_STEP_UP_REQUIRED", "Valid 6-digit TOTP code is required to change account email.", StatusCodes.Status401Unauthorized);
        }

        var newEmail = req.NewEmail.Trim();
        if (string.Equals(user.Email, newEmail, StringComparison.OrdinalIgnoreCase))
            throw new DomainException("SAME_EMAIL", "New email must differ from current email.");
        if (await _userManager.FindByEmailAsync(newEmail) is not null)
            throw new DomainException("EMAIL_ALREADY_EXISTS", "This email address is already registered.", StatusCodes.Status409Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var lockKey = ComputeAdvisoryLockKey($"email-change:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
        var now = DateTimeOffset.UtcNow;
        var prevTokens = await _db.EmailVerificationTokens
            .Where(t => t.UserId == userId && t.Purpose == "EmailChange" && t.ConsumedAtUtc == null)
            .ToListAsync(ct);
        foreach (var pt in prevTokens) pt.ConsumedAtUtc = now;

        var rawOtp = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var otpEntity = new EmailVerificationToken
        {
            UserId = user.Id,
            Email = newEmail,
            Purpose = "EmailChange",
            CodeSalt = salt,
            CodeHash = ComputeKeyedOtpHmac(rawOtp, salt),
            ExpiresAtUtc = now.AddMinutes(15),
            LastSentAtUtc = now
        };
        _db.EmailVerificationTokens.Add(otpEntity);
        StageOtpDelivery(otpEntity, rawOtp);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new RequestEmailChangeResponse(newEmail, otpEntity.ExpiresAtUtc, CanExposeSimulatedDevSecret ? rawOtp : null);
    }

    public async Task<AuthResponse> ConfirmEmailChangeAsync(string userId, ConfirmEmailChangeRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var newEmail = req.NewEmail.Trim();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var lockKey = ComputeAdvisoryLockKey($"email-change:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

        var token = await _db.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.Purpose == "EmailChange" && t.Email == newEmail && t.ConsumedAtUtc == null)
            .OrderByDescending(t => t.CreatedAtUtc)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("INVALID_OTP", "No active email-change verification code found.", StatusCodes.Status400BadRequest);

        var now = DateTimeOffset.UtcNow;
        if (token.ExpiresAtUtc < now)
            throw new DomainException("OTP_EXPIRED", "Verification code has expired.", StatusCodes.Status400BadRequest);
        if (token.AttemptCount >= token.MaxAttempts)
            throw new DomainException("OTP_MAX_ATTEMPTS_EXCEEDED", "Maximum verification attempts exceeded.", StatusCodes.Status429TooManyRequests);

        var providedHash = ComputeKeyedOtpHmac(req.Code.Trim(), token.CodeSalt);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token.CodeHash), Encoding.ASCII.GetBytes(providedHash)))
        {
            token.AttemptCount++;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new DomainException("INVALID_OTP", "Verification code is incorrect.", StatusCodes.Status400BadRequest);
        }

        if (await _userManager.FindByEmailAsync(newEmail) is not null)
            throw new DomainException("EMAIL_ALREADY_EXISTS", "This email address is already registered.", StatusCodes.Status409Conflict);

        token.ConsumedAtUtc = now;
        var oldEmail = user.Email;
        user.Email = newEmail;
        user.UserName = newEmail;
        user.EmailConfirmed = true;
        await _userManager.UpdateAsync(user);
        await _userManager.UpdateSecurityStampAsync(user);

        // Revoke all previous sessions upon email change
        var oldSessions = await _db.UserSessions.Where(s => s.UserId == user.Id && !s.IsRevoked).ToListAsync(ct);
        foreach (var os in oldSessions) { os.IsRevoked = true; os.RevokedAtUtc = now; }

        await RecordAuditAsync(user.Id, "Authenticated", "User", user.Id, "ConfirmEmailChange", new { OldEmail = oldEmail, NewEmail = newEmail }, ct);
        await CommerceNotifications.ToAccountAsync(_db, user.Id, null, "N02", $"email-change:{token.Id}", "AccountSecurity", user.Id,
            "/account/security", "Địa chỉ email tài khoản đã thay đổi", "Account email changed", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        _hubRegistry.AbortUser(user.Id);

        var roles = await _userManager.GetRolesAsync(user);
        var newSession = await CreateUserSessionAsync(user.Id, req.IssueCookie ? "Cookie+Jwt" : "Jwt", "WebClient", ct);
        if (req.IssueCookie) await SignInWithSessionClaimsAsync(user, newSession.Id);
        var (jwt, expiresAt) = _jwt.CreateToken(user, roles, newSession.Id);
        return new AuthResponse(jwt, expiresAt, ToProfile(user, roles));
    }

    public async Task CloseAccountAsync(string userId, CloseAccountRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        if (!await _userManager.CheckPasswordAsync(user, req.CurrentPassword))
            throw new DomainException("INVALID_PASSWORD", "Current password is incorrect.", StatusCodes.Status401Unauthorized);

        if (user.MfaEnabled)
        {
            var secret = UnprotectMfaSecret(user.MfaSecretProtected);
            if (string.IsNullOrWhiteSpace(req.TotpCode) || string.IsNullOrWhiteSpace(secret) || !TotpHelper.VerifyCode(secret, req.TotpCode))
                throw new DomainException("MFA_STEP_UP_REQUIRED", "Valid 6-digit TOTP code is required to close account.", StatusCodes.Status401Unauthorized);
        }

        // A-P0-10: Block Owner ALWAYS, and block Seller if sole active Seller (never brick store governance!)
        var roles = await _userManager.GetRolesAsync(user);
        if (roles.Contains(AppRoles.Owner))
        {
            throw new DomainException("PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED",
                "Owner accounts cannot be self-closed.",
                StatusCodes.Status409Conflict);
        }
        if (roles.Contains(AppRoles.Seller))
        {
            var sellers = await _userManager.GetUsersInRoleAsync(AppRoles.Seller);
            var otherActiveSellers = sellers.Count(s => s.Id != user.Id && s.IsActive);
            if (otherActiveSellers == 0)
            {
                throw new DomainException("PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED",
                    "The sole active Seller account cannot be self-closed.",
                    StatusCodes.Status409Conflict);
            }
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var lockKey = ComputeAdvisoryLockKey($"close-account:{user.Id}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);

        // Fail-closed guard: block closure if ANY active orders, unpaid obligations, pending refunds, active custom requests, or open cases exist!
        var customerOrderIds = await _db.Orders.Where(o => o.CustomerId == userId).Select(o => o.Id).ToListAsync(ct);
        var hasPendingOrders = await _db.Orders.AnyAsync(
            o => o.CustomerId == userId && o.Status != Domain.Enums.OrderStatus.Completed && o.Status != Domain.Enums.OrderStatus.Cancelled, ct);
        var hasUnpaidObligations = customerOrderIds.Count > 0 && await _db.PaymentObligations.AnyAsync(
            ob => customerOrderIds.Contains(ob.OrderId) && (ob.Status == Domain.Enums.ObligationStatus.Pending || ob.Status == Domain.Enums.ObligationStatus.PartiallyPaid || ob.Status == Domain.Enums.ObligationStatus.AwaitingCustomerApproval), ct);
        var hasPendingRefunds = customerOrderIds.Count > 0 && await _db.RefundRecords.AnyAsync(
            r => customerOrderIds.Contains(r.OrderId) && (r.Status == Domain.Enums.RefundStatus.PendingApproval || r.Status == Domain.Enums.RefundStatus.Approved), ct);
        var hasActiveCustomRequests = await _db.CustomDesignRequests.AnyAsync(
            c => c.CustomerId == userId && c.Status != Domain.Enums.CustomRequestStatus.Cancelled && c.Status != Domain.Enums.CustomRequestStatus.ConvertedToOrder, ct);
        var hasOpenCases = await _db.AfterSalesCases.AnyAsync(
            c => (c.OpenedByUserId == userId || customerOrderIds.Contains(c.OrderId)) &&
                 (c.Status == Domain.Enums.AfterSalesStatus.Open || c.Status == Domain.Enums.AfterSalesStatus.UnderReview || c.Status == Domain.Enums.AfterSalesStatus.InspectionPending || c.Status == Domain.Enums.AfterSalesStatus.Approved), ct);

        if (hasPendingOrders || hasUnpaidObligations || hasPendingRefunds || hasActiveCustomRequests || hasOpenCases)
        {
            throw new DomainException(
                "ACCOUNT_CLOSURE_BLOCKED_PENDING_OBLIGATIONS",
                "Cannot close account while active orders, unpaid obligations, pending refunds, active custom requests, or open after-sales cases exist.",
                StatusCodes.Status409Conflict);
        }

        var now = DateTimeOffset.UtcNow;
        user.IsActive = false;
        user.ClosedAtUtc = now;
        await _userManager.UpdateAsync(user);
        await _userManager.UpdateSecurityStampAsync(user);

        var activeSessions = await _db.UserSessions.Where(s => s.UserId == userId && !s.IsRevoked).ToListAsync(ct);
        foreach (var s in activeSessions) { s.IsRevoked = true; s.RevokedAtUtc = now; }
        await _signInManager.SignOutAsync();

        // Historical orders, audit events and financial ledgers remain preserved intact!
        await RecordAuditAsync(userId, "Authenticated", "User", userId, "CloseAccount", new { req.Reason, ClosedAtUtc = now }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortUser(userId);
    }

    public async Task<SellerCapabilitiesDto> UpdateSellerCapabilitiesAsync(string ownerId, string sellerUserId, UpdateSellerCapabilitiesRequest req, CancellationToken ct)
    {
        var seller = await _userManager.FindByIdAsync(sellerUserId) ?? throw new KeyNotFoundException("Seller not found.");
        if (!await _userManager.IsInRoleAsync(seller, AppRoles.Seller))
            throw new DomainException("TARGET_NOT_SELLER", "Target account is not a Seller.");

        seller.CanManageProviderIntegrations = req.CanManageProviderIntegrations;
        await _userManager.UpdateAsync(seller);
        await RecordAuditAsync(ownerId, AppRoles.Owner, "SellerCapability", seller.Id, "UpdateSellerCapabilities",
            new { seller.Email, req.CanManageProviderIntegrations, req.Reason }, ct);
        await _db.SaveChangesAsync(ct);
        return new SellerCapabilitiesDto(seller.Id, seller.Email ?? string.Empty, seller.CanManageProviderIntegrations);
    }

    public async Task<RotateProviderConfigResponse> RotateProviderConfigAsync(string sellerId, RotateProviderConfigRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var seller = await _userManager.FindByIdAsync(sellerId) ?? throw new KeyNotFoundException("Seller not found.");
        if (!seller.CanManageProviderIntegrations)
        {
            throw new DomainException(
                "PRIVILEGED_CAPABILITY_REQUIRED",
                "Owner must grant CanManageProviderIntegrations capability before rotating provider configurations.",
                StatusCodes.Status403Forbidden);
        }

        // Enforce MFA step-up when Seller has MFA enabled
        if (seller.MfaEnabled)
        {
            var secret = UnprotectMfaSecret(seller.MfaSecretProtected);
            if (string.IsNullOrWhiteSpace(req.TotpCode) || string.IsNullOrWhiteSpace(secret) || !TotpHelper.VerifyCode(secret, req.TotpCode))
                throw new DomainException("MFA_STEP_UP_REQUIRED", "Valid 6-digit TOTP code is required for sensitive provider configuration rotation.", StatusCodes.Status401Unauthorized);
        }

        // Safe local-only mode validation (never stores plaintext secrets or activates unverified live credentials)
        var allowedModes = new[] { "LocalSimulation", "Disabled", "SandboxPendingCredentials", CloudflareWorkersAiFreeAdapter.Mode, "SePay", "Ghn", "Smtp" };
        if (!allowedModes.Contains(req.TargetMode, StringComparer.OrdinalIgnoreCase))
            throw new DomainException("UNSUPPORTED_PROVIDER_MODE", "Target mode must be local/disabled/pending or an explicitly verified supported provider for this integration.");
        if (string.Equals(req.TargetMode, CloudflareWorkersAiFreeAdapter.Mode, StringComparison.OrdinalIgnoreCase))
        {
            var configured = _configuration.GetSection(CloudflareWorkersAiOptions.SectionName).Get<CloudflareWorkersAiOptions>();
            if (!string.Equals(req.ProviderType.Trim(), "ai", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_configuration["Providers:AiMode"], CloudflareWorkersAiFreeAdapter.Mode, StringComparison.OrdinalIgnoreCase) ||
                configured?.IsReady != true || !_configuration.GetValue<bool>("CloudflareAi:LiveSmokeVerified"))
                throw new DomainException("CLOUDFLARE_NOT_CONFIGURED", "Set up and verify a free-plan Cloudflare account in the deployment secret store first.", StatusCodes.Status409Conflict);
            if (!seller.MfaEnabled) throw new DomainException("MFA_REQUIRED", "AI provider activation requires enrolled MFA.", StatusCodes.Status403Forbidden);
        }

        var canonicalMode = allowedModes.Single(m => string.Equals(m, req.TargetMode, StringComparison.OrdinalIgnoreCase));
        var integration = req.ProviderType.Trim().ToLowerInvariant();
        var realMode = canonicalMode is "SePay" or "Ghn" or "Smtp";
        if (realMode)
        {
            if (!seller.MfaEnabled) throw new DomainException("MFA_REQUIRED", "Real provider activation requires enrolled MFA.", StatusCodes.Status403Forbidden);
            var providerSetting = canonicalMode switch { "SePay" => "PaymentMode", "Ghn" => "ShippingMode", _ => "EmailMode" };
            var expectedProvider = canonicalMode switch { "SePay" => "payment", "Ghn" => "shipping", _ => "email" };
            var verifiedSetting = $"LiveProviders:{canonicalMode}IntegrationVerified";
            if (integration != expectedProvider || !string.Equals(_configuration[$"Providers:{providerSetting}"], canonicalMode, StringComparison.OrdinalIgnoreCase) ||
                !_configuration.GetValue<bool>(verifiedSetting) || string.IsNullOrWhiteSpace(req.ConfigurationReference) ||
                (canonicalMode == "SePay" && _configuration.GetSection(SePayPollingOptions.SectionName).Get<SePayPollingOptions>()?.IsReady != true))
                throw new DomainException("LIVE_PROVIDER_NOT_VERIFIED", "Real provider activation requires deployment credentials, explicitly recorded verified staging evidence and a configuration reference.", StatusCodes.Status409Conflict);
        }
        var settings = await _db.StoreSettings.FirstAsync(ct);
        var provider = req.ProviderType.Trim();
        switch (provider.ToLowerInvariant())
        {
            case "payment":
                settings.PaymentProviderMode = canonicalMode;
                settings.PaymentProviderVerified = canonicalMode == "SePay" && realMode;
                break;
            case "shipping":
                settings.ShippingProviderMode = canonicalMode;
                settings.ShippingProviderVerified = canonicalMode == "Ghn" && realMode;
                break;
            case "email":
                settings.EmailProviderMode = canonicalMode;
                break;
            case "ai":
                settings.AiProviderMode = canonicalMode;
                break;
            default:
                throw new DomainException("UNKNOWN_PROVIDER_TYPE", "ProviderType must be payment, shipping, email, or ai.");
        }

        settings.SettingsVersion++;
        settings.UpdatedAtUtc = DateTimeOffset.UtcNow;
        settings.UpdatedByUserId = sellerId;
        await RecordAuditAsync(sellerId, AppRoles.Seller, "ProviderConfig", provider, "RotateProviderConfig",
            new { provider, TargetMode = canonicalMode, HasConfigurationReference = !string.IsNullOrWhiteSpace(req.ConfigurationReference) }, ct);
        foreach (var role in new[] { AppRoles.Owner, AppRoles.Seller })
            await CommerceNotifications.ToRoleAsync(_db, role, "N39", $"provider-config:{settings.SettingsVersion}:{provider}", "StoreSettings", "1",
                role == AppRoles.Owner ? "/owner/dashboard" : "/seller/settings/integrations", "Cấu hình dịch vụ đã thay đổi",
                "Provider configuration changed", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var verified = provider.Equals("payment", StringComparison.OrdinalIgnoreCase) ? settings.PaymentProviderVerified
            : provider.Equals("shipping", StringComparison.OrdinalIgnoreCase) ? settings.ShippingProviderVerified
            : false;
        return new RotateProviderConfigResponse(provider, canonicalMode, verified, settings.UpdatedAtUtc);
    }

    public async Task<UserProfileDto> GetProfileAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var roles = await _userManager.GetRolesAsync(user);
        return ToProfile(user, roles);
    }

    public async Task<UserProfileDto> UpdateProfileAsync(string userId, UpdateProfileRequest req, CancellationToken ct = default)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");

        if (req.AvatarMediaId.HasValue)
        {
            var validAvatar = await _db.PrivateMediaAssets.AnyAsync(
                m => m.Id == req.AvatarMediaId.Value && m.OwnerUserId == userId && m.Scope == MediaAccessScope.PublicAvatar, ct);
            if (!validAvatar)
            {
                throw new DomainException("INVALID_AVATAR_MEDIA", "Avatar media must be an uploaded PublicAvatar owned by your account.");
            }
            user.AvatarMediaId = req.AvatarMediaId.Value;
        }

        user.FullName = req.FullName.Trim();
        user.PreferredLanguage = req.PreferredLanguage;
        if (req.PhoneNumber is not null) user.PhoneNumber = string.IsNullOrWhiteSpace(req.PhoneNumber) ? null : req.PhoneNumber.Trim();
        if (req.MarketingOptIn.HasValue) user.MarketingOptIn = req.MarketingOptIn.Value;
        if (req.TransactionalEmailOptIn.HasValue) user.TransactionalEmailOptIn = req.TransactionalEmailOptIn.Value;
        if (req.LeaderboardPublicConsent.HasValue) user.LeaderboardPublicConsent = req.LeaderboardPublicConsent.Value;
        if (req.LeaderboardDisplayName is not null)
        {
            user.LeaderboardDisplayName = string.IsNullOrWhiteSpace(req.LeaderboardDisplayName) ? null : req.LeaderboardDisplayName.Trim();
        }

        await _userManager.UpdateAsync(user);
        var roles = await _userManager.GetRolesAsync(user);
        return ToProfile(user, roles);
    }

    public async Task ChangePasswordAsync(string userId, ChangePasswordRequest req, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{userId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var res = await _userManager.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
        if (!res.Succeeded)
        {
            throw new DomainException("PASSWORD_CHANGE_FAILED", string.Join("; ", res.Errors.Select(e => e.Description)));
        }
        var now = DateTimeOffset.UtcNow;
        var active = await _db.UserSessions.Where(s => s.UserId == userId && !s.IsRevoked).ToListAsync(ct);
        foreach (var s in active)
        {
            s.IsRevoked = true;
            s.RevokedAtUtc = now;
        }
        await _userManager.UpdateSecurityStampAsync(user);
        await CommerceNotifications.ToAccountAsync(_db, userId, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", userId,
            "/account/security", "Mật khẩu tài khoản đã thay đổi", "Account password changed", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await _signInManager.SignOutAsync();
        _hubRegistry.AbortUser(userId);
    }

    // --- TOTP MFA (Encrypted at rest via IDataProtector, pending setup isolated, re-auth enforced, hashed recovery codes) ---
    public async Task<MfaSetupResponse> SetupMfaAsync(string userId, MfaSetupRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");

        // Require recent re-authentication (current password + current TOTP if MFA already active)
        if (!await _userManager.CheckPasswordAsync(user, req.CurrentPassword))
        {
            throw new DomainException("REAUTH_REQUIRED", "Current password is required to configure MFA.", StatusCodes.Status401Unauthorized);
        }
        if (user.MfaEnabled)
        {
            var activeSecret = UnprotectMfaSecret(user.MfaSecretProtected);
            if (string.IsNullOrWhiteSpace(req.CurrentTotpCode) || string.IsNullOrWhiteSpace(activeSecret) || !TotpHelper.VerifyCode(activeSecret, req.CurrentTotpCode))
            {
                throw new DomainException("MFA_REAUTH_REQUIRED", "Current 6-digit TOTP code is required to reconfigure active MFA.", StatusCodes.Status401Unauthorized);
            }
        }

        var rawSecret = TotpHelper.GenerateBase32Secret();
        // Store encrypted in pending slot ONLY — never disturbs active MfaSecretProtected or MfaEnabled!
        user.MfaPendingSecretProtected = _mfaProtector.Protect(rawSecret);
        await _userManager.UpdateAsync(user);
        return new MfaSetupResponse(rawSecret, TotpHelper.BuildOtpAuthUri("Decorex", user.Email ?? user.Id, rawSecret));
    }

    public async Task<MfaConfirmResponse> ConfirmMfaAsync(string userId, MfaConfirmRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{userId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var pendingSecret = UnprotectMfaSecret(user.MfaPendingSecretProtected);
        if (string.IsNullOrWhiteSpace(pendingSecret))
        {
            throw new DomainException("MFA_NOT_INITIALIZED", "Please initiate MFA setup before confirming.");
        }
        if (!TotpHelper.VerifyCode(pendingSecret, req.Code))
        {
            throw new DomainException("INVALID_TOTP_CODE", "The provided 6-digit authenticator code is invalid.");
        }

        // Generate 8 one-time recovery codes (returned ONCE; stored as keyed HMAC hashes)
        var rawRecoveryCodes = new List<string>(8);
        var hashedRecoveryCodes = new List<string>(8);
        for (int i = 0; i < 8; i++)
        {
            var code = $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(2))}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(2))}";
            rawRecoveryCodes.Add(code);
            hashedRecoveryCodes.Add(ComputeKeyedOtpHmac(code, user.Id));
        }

        user.MfaSecretProtected = user.MfaPendingSecretProtected;
        user.MfaPendingSecretProtected = null;
        user.MfaEnabled = true;
        user.MfaRecoveryCodeHashesJson = JsonSerializer.Serialize(hashedRecoveryCodes);
        await _userManager.UpdateAsync(user);
        await _userManager.UpdateSecurityStampAsync(user);
        var activeSessions = await _db.UserSessions.Where(session => session.UserId == userId && !session.IsRevoked).ToListAsync(ct);
        foreach (var session in activeSessions) { session.IsRevoked = true; session.RevokedAtUtc = DateTimeOffset.UtcNow; }
        await RecordAuditAsync(user.Id, "User", "User", user.Id, "EnableMfa", new { user.Email }, ct);
        await CommerceNotifications.ToAccountAsync(_db, userId, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", userId,
            "/account/security", "Xác thực hai yếu tố đã bật", "Multi-factor authentication enabled", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortUser(userId);

        return new MfaConfirmResponse(rawRecoveryCodes);
    }

    public async Task DisableMfaAsync(string userId, MfaDisableRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{userId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        if (!await _userManager.CheckPasswordAsync(user, req.Password))
        {
            throw new DomainException("INVALID_CREDENTIALS", "Current password is incorrect.", StatusCodes.Status401Unauthorized);
        }
        if (user.MfaEnabled)
        {
            var valid = false;
            if (!string.IsNullOrWhiteSpace(req.Code))
            {
                var secret = UnprotectMfaSecret(user.MfaSecretProtected);
                valid = !string.IsNullOrWhiteSpace(secret) && TotpHelper.VerifyCode(secret, req.Code);
            }
            else if (!string.IsNullOrWhiteSpace(req.RecoveryCode))
            {
                valid = await TryConsumeRecoveryCodeAsync(user, req.RecoveryCode);
            }
            if (!valid)
            {
                throw new DomainException("INVALID_TOTP_CODE", "A valid 6-digit authenticator code or recovery code is required.");
            }
        }
        user.MfaEnabled = false;
        user.MfaSecretProtected = null;
        user.MfaPendingSecretProtected = null;
        user.MfaRecoveryCodeHashesJson = null;
        await _userManager.UpdateAsync(user);
        await _userManager.UpdateSecurityStampAsync(user);
        var activeSessions = await _db.UserSessions.Where(session => session.UserId == userId && !session.IsRevoked).ToListAsync(ct);
        foreach (var session in activeSessions) { session.IsRevoked = true; session.RevokedAtUtc = DateTimeOffset.UtcNow; }
        await RecordAuditAsync(user.Id, "User", "User", user.Id, "DisableMfa", new { user.Email }, ct);
        await CommerceNotifications.ToAccountAsync(_db, userId, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", userId,
            "/account/security", "Xác thực hai yếu tố đã tắt", "Multi-factor authentication disabled", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortUser(userId);
    }

    // --- Owner-only Seller Account Management ---
    public async Task<IReadOnlyList<SellerAccountSummaryDto>> ListSellersAsync(CancellationToken ct)
    {
        var sellers = await _userManager.GetUsersInRoleAsync(AppRoles.Seller);
        return sellers
            .OrderByDescending(s => s.CreatedAtUtc)
            .Select(s => new SellerAccountSummaryDto(s.Id, s.Email ?? "", s.FullName, s.IsActive, s.OnboardingCompleted, s.CreatedAtUtc, s.CanManageProviderIntegrations))
            .ToList();
    }

    public async Task<IReadOnlyList<SellerInvitationSummaryDto>> ListSellerInvitationsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await _db.SellerInvitations.OrderByDescending(i => i.CreatedAtUtc).Take(100).ToListAsync(ct);
        return rows.Select(i =>
        {
            var status = i.AcceptedAtUtc.HasValue ? "Accepted"
                : i.RevokedAtUtc.HasValue ? "Revoked"
                : i.ExpiresAtUtc < now ? "Expired"
                : "Pending";
            return new SellerInvitationSummaryDto(i.Id, i.Email, i.FullName, i.CreatedAtUtc, i.ExpiresAtUtc, i.AcceptedAtUtc, i.RevokedAtUtc, status);
        }).ToList();
    }

    public async Task<InviteSellerResponse> InviteSellerAsync(string ownerId, InviteSellerRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042020);", ct);
        var email = req.Email.Trim();
        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            throw new DomainException("EMAIL_ALREADY_REGISTERED", "User already exists.", StatusCodes.Status409Conflict);
        }

        var now = DateTimeOffset.UtcNow;
        var hasActiveInvite = await _db.SellerInvitations.AnyAsync(
            i => i.Email.ToUpper() == email.ToUpper() && i.AcceptedAtUtc == null && i.RevokedAtUtc == null && i.ExpiresAtUtc > now, ct);
        if (hasActiveInvite)
        {
            throw new DomainException("ACTIVE_INVITATION_EXISTS", "An active invitation already exists for this email. Revoke or resend it instead.", StatusCodes.Status409Conflict);
        }

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var invitation = new SellerInvitation
        {
            Email = email,
            FullName = req.FullName.Trim(),
            TokenHash = HashToken(rawToken),
            InvitedByOwnerId = ownerId,
            ExpiresAtUtc = now.AddHours(24)
        };
        _db.SellerInvitations.Add(invitation);
        StageInvitationDelivery(invitation, rawToken);
        await RecordAuditAsync(ownerId, AppRoles.Owner, "SellerInvitation", invitation.Id.ToString(), "InviteSeller", new { email }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new InviteSellerResponse(invitation.Id, email, CanExposeSimulatedDevSecret ? rawToken : null, invitation.ExpiresAtUtc);
    }

    public async Task RevokeSellerInvitationAsync(string ownerId, Guid invitationId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042020);", ct);
        var inv = await _db.SellerInvitations.FirstOrDefaultAsync(i => i.Id == invitationId, ct)
            ?? throw new KeyNotFoundException("Invitation not found.");
        if (inv.AcceptedAtUtc.HasValue)
        {
            throw new DomainException("INVITATION_ALREADY_ACCEPTED", "Accepted invitations cannot be revoked.");
        }
        inv.RevokedAtUtc = DateTimeOffset.UtcNow;
        await RecordAuditAsync(ownerId, AppRoles.Owner, "SellerInvitation", inv.Id.ToString(), "RevokeInvitation", new { inv.Email }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<InviteSellerResponse> ResendSellerInvitationAsync(string ownerId, Guid invitationId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042020);", ct);
        var old = await _db.SellerInvitations.FirstOrDefaultAsync(i => i.Id == invitationId, ct)
            ?? throw new KeyNotFoundException("Invitation not found.");
        if (old.AcceptedAtUtc.HasValue)
        {
            throw new DomainException("INVITATION_ALREADY_ACCEPTED", "Accepted invitations cannot be resent.");
        }
        var now = DateTimeOffset.UtcNow;
        old.RevokedAtUtc = now;

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var fresh = new SellerInvitation
        {
            Email = old.Email,
            FullName = old.FullName,
            TokenHash = HashToken(rawToken),
            InvitedByOwnerId = ownerId,
            ExpiresAtUtc = now.AddHours(24)
        };
        _db.SellerInvitations.Add(fresh);
        StageInvitationDelivery(fresh, rawToken);
        await RecordAuditAsync(ownerId, AppRoles.Owner, "SellerInvitation", fresh.Id.ToString(), "ResendInvitation", new { old.Email, ReplacedInvitationId = old.Id }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new InviteSellerResponse(fresh.Id, fresh.Email, CanExposeSimulatedDevSecret ? rawToken : null, fresh.ExpiresAtUtc);
    }

    public async Task<AuthResponse> AcceptSellerInvitationAsync(AcceptSellerInvitationRequest req, CancellationToken ct)
    {
        var hash = HashToken(req.Token.Trim());
        var now = DateTimeOffset.UtcNow;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042020);", ct);
        var inv = await _db.SellerInvitations
            .Where(i => i.Email.ToUpper() == req.Email.Trim().ToUpper() && i.TokenHash == hash && i.AcceptedAtUtc == null && i.RevokedAtUtc == null)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("INVALID_INVITATION", "Invitation token is invalid, revoked, or already used.");

        if (inv.ExpiresAtUtc < now)
        {
            throw new DomainException("INVITATION_EXPIRED", "Invitation token has expired.");
        }

        inv.AcceptedAtUtc = now;
        await _db.SaveChangesAsync(ct);

        var seller = new ApplicationUser
        {
            UserName = inv.Email,
            Email = inv.Email,
            EmailConfirmed = true,
            FullName = inv.FullName,
            PreferredLanguage = "vi",
            IsActive = true,
            OnboardingCompleted = false
        };

        var created = await _userManager.CreateAsync(seller, req.Password);
        if (!created.Succeeded)
        {
            await tx.RollbackAsync(ct);
            throw new DomainException("SELLER_CREATE_FAILED", string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        var granted = await _userManager.AddToRoleAsync(seller, AppRoles.Seller);
        if (!granted.Succeeded)
        {
            await tx.RollbackAsync(ct);
            throw new DomainException("SELLER_CREATE_FAILED", "Could not assign the Seller role.");
        }
        await RecordAuditAsync(seller.Id, AppRoles.Seller, "SellerInvitation", inv.Id.ToString(), "AcceptInvitation", new { inv.Email }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var roles = await _userManager.GetRolesAsync(seller);
        var session = await CreateUserSessionAsync(seller.Id, req.IssueCookie ? "Cookie+Jwt" : "Jwt", "WebClient", ct);
        if (req.IssueCookie) await SignInWithSessionClaimsAsync(seller, session.Id);
        var (token, expiresAt) = _jwt.CreateToken(seller, roles, session.Id);
        return new AuthResponse(token, expiresAt, ToProfile(seller, roles));
    }

    public async Task SetSellerActiveStatusAsync(string ownerId, string sellerUserId, bool isActive, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var securityLock = ComputeAdvisoryLockKey($"security:{sellerUserId}");
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({securityLock});", ct);
        var seller = await _userManager.FindByIdAsync(sellerUserId) ?? throw new KeyNotFoundException("Seller not found.");
        if (!await _userManager.IsInRoleAsync(seller, AppRoles.Seller))
        {
            throw new DomainException("TARGET_NOT_SELLER", "Target account is not a Seller.");
        }

        if (seller.IsActive == isActive) return;
        seller.IsActive = isActive;
        await _userManager.UpdateAsync(seller);
        await _userManager.UpdateSecurityStampAsync(seller);
        if (!isActive)
        {
            var now = DateTimeOffset.UtcNow;
            var activeSessions = await _db.UserSessions.Where(s => s.UserId == seller.Id && !s.IsRevoked).ToListAsync(ct);
            foreach (var s in activeSessions)
            {
                s.IsRevoked = true;
                s.RevokedAtUtc = now;
            }
        }
        await RecordAuditAsync(ownerId, AppRoles.Owner, "User", seller.Id, isActive ? "UnlockSeller" : "LockSeller", new { isActive }, ct);
        await CommerceNotifications.ToAccountAsync(_db, seller.Id, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", seller.Id,
            "/account/security", isActive ? "Tài khoản đã được mở khóa" : "Tài khoản đã bị khóa",
            isActive ? "Account unlocked" : "Account locked", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (!isActive)
        {
            _hubRegistry.AbortUser(seller.Id);
        }
    }

    // --- Store Settings & Onboarding ---
    public async Task<StoreSettingsDto> GetStoreSettingsAsync(CancellationToken ct)
    {
        var s = await _db.StoreSettings.FirstOrDefaultAsync(ct) ?? new StoreSettings();
        return ToStoreSettingsDto(s);
    }

    public async Task<StoreSettingsDto> UpdateStoreSettingsAsync(string sellerId, UpdateStoreSettingsRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        if (string.IsNullOrWhiteSpace(req.PickupProvinceCode) != string.IsNullOrWhiteSpace(req.PickupWardCode))
            throw new DomainException("INVALID_LOCALITY", "Select both province and ward, or leave both unset.");
        if (!string.IsNullOrWhiteSpace(req.ContactEmail) && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(req.ContactEmail))
            throw new DomainException("INVALID_CONTACT_EMAIL", "Public contact email is invalid.");
        foreach (var raw in new[] { req.FacebookUrl, req.InstagramUrl, req.TikTokUrl, req.ZaloUrl })
            if (!string.IsNullOrWhiteSpace(raw) && (!Uri.TryCreate(raw, UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(link.UserInfo)))
                throw new DomainException("INVALID_SOCIAL_URL", "Public social links must be HTTPS URLs.");
        var requireOfficial = _env.IsProduction();
        if (!string.IsNullOrWhiteSpace(req.PickupProvinceCode) && !string.IsNullOrWhiteSpace(req.PickupWardCode))
        {
            var validWard = await _db.LocalityWards.AnyAsync(w => w.Code == req.PickupWardCode && w.ProvinceCode == req.PickupProvinceCode && w.IsActive && w.Province.IsActive && (!requireOfficial || (w.IsOfficial && w.Province.IsOfficial)), ct);
            if (!validWard)
            {
                throw new DomainException("INVALID_LOCALITY", "Pickup ward does not belong to the selected province.");
            }
        }

        var s = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        if (s is null)
        {
            s = new StoreSettings { Id = 1 };
            _db.StoreSettings.Add(s);
        }

        if (req.ExpectedSettingsVersion.HasValue && req.ExpectedSettingsVersion.Value != s.SettingsVersion)
            throw new DomainException("STORE_SETTINGS_CHANGED", "The store settings changed. Reload before updating.", StatusCodes.Status409Conflict);
        if (requireOfficial && !req.IsStorePaused && (string.Equals(_configuration["Providers:ShippingMode"], "Disabled", StringComparison.OrdinalIgnoreCase) || !s.PaymentProviderVerified || !s.ShippingProviderVerified))
            throw new PrerequisiteMissingException("Cannot open purchases before payment and shipping are verified.", new[] { "VerifiedPaymentProvider", "VerifiedShippingProvider" }, "/seller/settings");

        s.StoreNameVi = req.StoreNameVi.Trim();
        s.StoreNameEn = req.StoreNameEn.Trim();
        s.ContactPhone = req.ContactPhone?.Trim();
        s.ContactEmail = req.ContactEmail?.Trim();
        s.PickupAddressLine = req.PickupAddressLine?.Trim();
        s.PickupProvinceCode = req.PickupProvinceCode?.Trim();
        s.PickupWardCode = req.PickupWardCode?.Trim();
        s.IsStorePaused = req.IsStorePaused;
        s.CodEnabled = req.CodEnabled;
        s.MaxCodAmountVnd = req.MaxCodAmountVnd;
        s.DefaultCatalogDepositPercent = req.DefaultCatalogDepositPercent;
        s.MadeToOrderDepositPercent = req.MadeToOrderDepositPercent;
        s.CustomOrderDepositPercent = req.CustomOrderDepositPercent;
        s.PaymentHoldMinutes = FixedPaymentHoldMinutes; // C44 / Gate S: Dev-fixed 15 minutes
        s.GlobalBackorderCapacityLimit = req.GlobalBackorderCapacityLimit;
        s.ManualAlternateCarrierEnabled = req.ManualAlternateCarrierEnabled;
        s.LoyaltyProgramEnabled = req.LoyaltyProgramEnabled;
        s.FreeAiAssistantEnabled = req.FreeAiAssistantEnabled;

        if (req.LogoMediaUrl is not null) s.LogoMediaUrl = string.IsNullOrWhiteSpace(req.LogoMediaUrl) ? null : req.LogoMediaUrl.Trim();
        if (req.FaviconMediaUrl is not null) s.FaviconMediaUrl = string.IsNullOrWhiteSpace(req.FaviconMediaUrl) ? null : req.FaviconMediaUrl.Trim();
        if (req.TaglineVi is not null) s.TaglineVi = string.IsNullOrWhiteSpace(req.TaglineVi) ? null : req.TaglineVi.Trim();
        if (req.TaglineEn is not null) s.TaglineEn = string.IsNullOrWhiteSpace(req.TaglineEn) ? null : req.TaglineEn.Trim();
        if (req.FacebookUrl is not null) s.SocialFacebookUrl = string.IsNullOrWhiteSpace(req.FacebookUrl) ? null : req.FacebookUrl.Trim();
        if (req.InstagramUrl is not null) s.SocialInstagramUrl = string.IsNullOrWhiteSpace(req.InstagramUrl) ? null : req.InstagramUrl.Trim();
        if (req.TikTokUrl is not null) s.SocialTiktokUrl = string.IsNullOrWhiteSpace(req.TikTokUrl) ? null : req.TikTokUrl.Trim();
        if (req.ZaloUrl is not null) s.SocialZaloUrl = string.IsNullOrWhiteSpace(req.ZaloUrl) ? null : req.ZaloUrl.Trim();
        if (req.SupportHoursJson is not null) s.SupportHoursJson = string.IsNullOrWhiteSpace(req.SupportHoursJson) ? null : req.SupportHoursJson.Trim();

        if (req.CodAllowedForStocked.HasValue) s.CodAllowedForStocked = req.CodAllowedForStocked.Value;
        if (req.CodAllowedForMadeToOrder.HasValue) s.CodAllowedForMadeToOrder = req.CodAllowedForMadeToOrder.Value;
        if (req.CodAllowedForCustom.HasValue) s.CodAllowedForCustom = req.CodAllowedForCustom.Value;
        if (req.CatalogDepositMode.HasValue) s.CatalogDepositMode = req.CatalogDepositMode.Value;
        if (req.DefaultCatalogDepositFixedVnd.HasValue) s.DefaultCatalogDepositFixedVnd = req.DefaultCatalogDepositFixedVnd.Value;
        if (req.MadeToOrderDepositMode.HasValue) s.MadeToOrderDepositMode = req.MadeToOrderDepositMode.Value;
        if (req.MadeToOrderDepositFixedVnd.HasValue) s.MadeToOrderDepositFixedVnd = req.MadeToOrderDepositFixedVnd.Value;

        s.SettingsVersion += 1;
        s.SellerOnboardingCompleted = !string.IsNullOrWhiteSpace(s.StoreNameVi) && !string.IsNullOrWhiteSpace(s.PickupWardCode);
        s.UpdatedAtUtc = DateTimeOffset.UtcNow;
        s.UpdatedByUserId = sellerId;

        await RecordAuditAsync(sellerId, AppRoles.Seller, "StoreSettings", "1", "UpdateStoreSettings",
            new { s.CodEnabled, s.IsStorePaused, s.SettingsVersion }, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToStoreSettingsDto(s);
    }

    public async Task<OnboardingChecklistDto> GetOnboardingChecklistAsync(string userId, string role, CancellationToken ct)
    {
        if (role == AppRoles.Seller)
        {
            var s = await _db.StoreSettings.FirstOrDefaultAsync(ct) ?? new StoreSettings();
            var hasPublishedProducts = await _db.Products.AnyAsync(p => p.IsPublished && !p.IsDiscontinued, ct);
            var steps = new List<OnboardingStepDto>
            {
                new("store_profile", "Thiết lập tên tiệm & liên hệ", "Configure store name & contact", !string.IsNullOrWhiteSpace(s.StoreNameVi), "/seller/settings"),
                new("pickup_address", "Cấu hình địa chỉ lấy hàng (Tỉnh/Phường)", "Configure pickup locality (Province/Ward)", !string.IsNullOrWhiteSpace(s.PickupWardCode), "/seller/settings"),
                new("payment_shipping", "Xác nhận kênh thanh toán & vận chuyển", "Verify payment & shipping providers", s.PaymentProviderVerified && s.ShippingProviderVerified, "/seller/settings/integrations"),
                new("first_product", "Đăng bán sản phẩm đầu tiên", "Publish first product", hasPublishedProducts, "/seller/catalog/new")
            };
            return new OnboardingChecklistDto(role, steps.All(x => x.Done), steps);
        }

        if (role == AppRoles.Customer)
        {
            var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
            var hasAddress = await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == userId, ct);
            var steps = new List<OnboardingStepDto>
            {
                new("profile_name", "Hoàn thiện họ tên & ngôn ngữ", "Complete name & preferred language", !string.IsNullOrWhiteSpace(user.FullName), "/account/profile"),
                new("default_address", "Thêm địa chỉ nhận hàng Việt Nam (Tỉnh/Phường)", "Add Vietnam delivery address (Province/Ward)", hasAddress, "/account/addresses")
            };
            return new OnboardingChecklistDto(role, steps.All(x => x.Done), steps);
        }

        var sellerCount = (await _userManager.GetUsersInRoleAsync(AppRoles.Seller)).Count;
        var ownerSteps = new List<OnboardingStepDto>
        {
            new("seller_provisioned", "Tạo hoặc mời tài khoản Seller", "Provision or invite Seller account", sellerCount > 0, "/owner/sellers")
        };
        return new OnboardingChecklistDto(role, ownerSteps.All(x => x.Done), ownerSteps);
    }

    // --- Authoritative Official Two-Tier Vietnam Locality (34 provinces / 3,321 wards) & Customer Addresses ---
    public async Task<LocalityCatalogMetaDto> GetLocalityMetaAsync(CancellationToken ct)
    {
        var meta = await _db.LocalityCatalogMeta.FirstOrDefaultAsync(ct);
        if (meta is not null)
        {
            return new LocalityCatalogMetaDto(meta.Version, meta.ChecksumSha256, meta.ProvinceCount, meta.WardCount, meta.ImportedAtUtc);
        }
        return new LocalityCatalogMetaDto(
            VietnamLocalityDataset.DatasetVersion,
            VietnamLocalityDataset.LoadOfficial().RecordsSha256,
            await _db.LocalityProvinces.CountAsync(p => p.IsOfficial && p.IsActive, ct),
            await _db.LocalityWards.CountAsync(w => w.IsOfficial && w.IsActive, ct),
            DateTimeOffset.UtcNow);
    }

    public async Task<IReadOnlyList<ProvinceDto>> GetProvincesAsync(string? search, int limit = 50, CancellationToken ct = default)
    {
        var capped = Math.Clamp(limit <= 0 ? 50 : limit, 1, 100);
        var q = _db.LocalityProvinces.Where(p => p.IsActive && p.IsOfficial);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var norm = TextNormalizer.NormalizeSearch(search);
            var raw = search.Trim().ToLowerInvariant();
            q = q.Where(p => p.NormalizedName.Contains(norm) || p.NameVi.ToLower().Contains(raw) || p.Code.ToLower().Contains(raw));
        }
        return await q.OrderBy(p => p.Code).Take(capped)
            .Select(p => new ProvinceDto(p.Code, p.NameVi, p.NameEn))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WardDto>> GetWardsByProvinceAsync(string provinceCode, string? search, int limit = 50, CancellationToken ct = default)
    {
        var capped = Math.Clamp(limit <= 0 ? 50 : limit, 1, 200);
        var q = _db.LocalityWards.Where(w => w.IsActive && w.ProvinceCode == provinceCode);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var norm = TextNormalizer.NormalizeSearch(search);
            var raw = search.Trim().ToLowerInvariant();
            q = q.Where(w => w.NormalizedName.Contains(norm) || w.NameVi.ToLower().Contains(raw) || w.Code.ToLower().Contains(raw));
        }
        return await q.OrderBy(w => w.Code).Take(capped)
            .Select(w => new WardDto(w.Code, w.ProvinceCode, w.NameVi, w.NameEn))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CustomerAddressDto>> GetCustomerAddressesAsync(string customerId, CancellationToken ct)
    {
        var addresses = await _db.CustomerAddresses
            .Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.CreatedAtUtc)
            .ToListAsync(ct);

        var pCodes = addresses.Select(a => a.ProvinceCode).Distinct().ToList();
        var wCodes = addresses.Select(a => a.WardCode).Distinct().ToList();
        var provinces = await _db.LocalityProvinces.Where(p => pCodes.Contains(p.Code)).ToDictionaryAsync(p => p.Code, p => p.NameVi, ct);
        var wards = await _db.LocalityWards.Where(w => wCodes.Contains(w.Code)).ToDictionaryAsync(w => w.Code, w => w.NameVi, ct);

        return addresses.Select(a => new CustomerAddressDto(
            a.Id,
            a.RecipientName,
            a.PhoneNumber,
            a.ProvinceCode,
            provinces.GetValueOrDefault(a.ProvinceCode, a.ProvinceCode),
            a.WardCode,
            wards.GetValueOrDefault(a.WardCode, a.WardCode),
            a.StreetLine,
            a.IsDefault)).ToList();
    }

    public async Task<CustomerAddressDto> AddCustomerAddressAsync(string customerId, UpsertCustomerAddressRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var addressLock = $"customer-address:{customerId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({addressLock}, 0));", ct);
        var requireOfficial = _env.IsProduction();
        var ward = await _db.LocalityWards
            .Include(w => w.Province)
            .FirstOrDefaultAsync(w => w.Code == req.WardCode && w.ProvinceCode == req.ProvinceCode && w.IsActive && w.Province.IsActive && (!requireOfficial || (w.IsOfficial && w.Province.IsOfficial)), ct);
        if (ward is null)
        {
            throw new DomainException("INVALID_LOCALITY", "Selected ward does not exist under the selected province (two-tier Vietnam locality required).");
        }

        var makeDefault = req.IsDefault || !await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == customerId && a.IsDefault, ct);
        if (makeDefault)
        {
            var existingDefaults = await _db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.IsDefault).ToListAsync(ct);
            foreach (var d in existingDefaults) d.IsDefault = false;
        }

        var address = new CustomerAddress
        {
            CustomerId = customerId,
            RecipientName = req.RecipientName.Trim(),
            PhoneNumber = req.PhoneNumber.Trim(),
            ProvinceCode = req.ProvinceCode,
            WardCode = req.WardCode,
            StreetLine = req.StreetLine.Trim(),
            IsDefault = makeDefault
        };
        _db.CustomerAddresses.Add(address);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CustomerAddressDto(
            address.Id,
            address.RecipientName,
            address.PhoneNumber,
            address.ProvinceCode,
            ward.Province.NameVi,
            address.WardCode,
            ward.NameVi,
            address.StreetLine,
            address.IsDefault);
    }

    public async Task DeleteCustomerAddressAsync(string customerId, Guid addressId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var addressLock = $"customer-address:{customerId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({addressLock}, 0));", ct);
        var addr = await _db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == addressId, ct)
            ?? throw new KeyNotFoundException("Address not found.");
        if (addr.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("Cannot delete another customer's address.");
        }

        var wasDefault = addr.IsDefault;
        _db.CustomerAddresses.Remove(addr);

        if (wasDefault || !await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == customerId && a.Id != addressId && a.IsDefault, ct))
        {
            var fallback = await _db.CustomerAddresses
                .Where(a => a.CustomerId == customerId && a.Id != addressId)
                .OrderByDescending(a => a.CreatedAtUtc)
                .FirstOrDefaultAsync(ct);
            if (fallback is not null)
            {
                fallback.IsDefault = true;
            }
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private string? UnprotectMfaSecret(string? protectedSecret)
    {
        if (string.IsNullOrWhiteSpace(protectedSecret)) return null;
        try
        {
            return _mfaProtector.Unprotect(protectedSecret);
        }
        catch
        {
            return null;
        }
    }

    private async Task<bool> TryConsumeRecoveryCodeAsync(ApplicationUser user, string recoveryCode)
    {
        if (string.IsNullOrWhiteSpace(user.MfaRecoveryCodeHashesJson)) return false;
        var hashes = JsonSerializer.Deserialize<List<string>>(user.MfaRecoveryCodeHashesJson) ?? new List<string>();
        var candidate = ComputeKeyedOtpHmac(recoveryCode.Trim().ToUpperInvariant(), user.Id);
        var matchIndex = hashes.FindIndex(h =>
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(h), Encoding.ASCII.GetBytes(candidate)));
        if (matchIndex < 0) return false;

        hashes.RemoveAt(matchIndex); // Single-use consumption
        user.MfaRecoveryCodeHashesJson = JsonSerializer.Serialize(hashes);
        await _userManager.UpdateAsync(user);
        return true;
    }

    private string ComputeKeyedOtpHmac(string code, string salt)
    {
        using var hmac = new HMACSHA256(_otpHmacKey);
        var bytes = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{salt}:{code}"));
        return Convert.ToHexString(bytes);
    }

    private static long ComputeAdvisoryLockKey(string scope)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(scope));
        return BitConverter.ToInt64(hash, 0);
    }

    private Task RecordAuditAsync(string actorId, string role, string entityType, string entityId, string action, object details, CancellationToken ct)
    {
        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorId,
            ActorRole = role,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            DetailsJson = JsonSerializer.Serialize(details)
        });
        return Task.CompletedTask;
    }

    private void StageInvitationDelivery(SellerInvitation invitation, string token)
    {
        _db.OutboxMessages.Add(new OutboxMessage { EventType = "SellerInvitation", RecipientEmail = invitation.Email,
            Subject = "Seller invitation - Decorex", DedupeKey = $"seller-invitation:{invitation.Id:N}",
            PayloadJson = JsonSerializer.Serialize(new InvitationDeliveryPayload(invitation.Id, _inviteDeliveryProtector.Protect(token))) });
    }

    private void StageOtpDelivery(EmailVerificationToken token, string rawOtp)
    {
        _db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = "EmailVerificationOtp", RecipientUserId = token.UserId, RecipientEmail = token.Email,
            Subject = token.Purpose switch { "EmailChange" => "Decorex email change verification",
                PasswordResetOtpPurpose => "Decorex password reset verification", _ => "Verify your Decorex account" },
            DedupeKey = $"otp:{token.Id:N}", PayloadJson = JsonSerializer.Serialize(new OtpDeliveryPayload(token.Id, _otpDeliveryProtector.Protect(rawOtp)))
        });
    }

    private static string GenerateNumericOtp() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private static string HashToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    private static UserProfileDto ToProfile(ApplicationUser user, IList<string> roles) =>
        new(
            user.Id,
            user.Email ?? "",
            user.FullName,
            user.PreferredLanguage,
            user.OnboardingCompleted,
            roles.ToList(),
            user.PhoneNumber,
            user.AvatarMediaId,
            user.AvatarMediaId.HasValue ? $"/api/v1/media/{user.AvatarMediaId.Value}" : null,
            user.EmailConfirmed,
            user.MarketingOptIn,
            user.LeaderboardPublicConsent,
            user.LeaderboardDisplayName,
            user.MfaEnabled,
            user.TransactionalEmailOptIn);

    private static StoreSettingsDto ToStoreSettingsDto(StoreSettings s) =>
        new(s.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail, s.PickupAddressLine,
            s.PickupProvinceCode, s.PickupWardCode, s.IsStorePaused, s.CodEnabled, s.MaxCodAmountVnd,
            s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
            FixedPaymentHoldMinutes, s.GlobalBackorderCapacityLimit, s.ManualAlternateCarrierEnabled,
            s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled, s.SellerOnboardingCompleted,
            s.PaymentProviderMode, s.PaymentProviderVerified, s.ShippingProviderMode, s.ShippingProviderVerified,
            s.EmailProviderMode, s.AiProviderMode, s.UpdatedAtUtc,
            s.LogoMediaUrl, s.FaviconMediaUrl, s.TaglineVi, s.TaglineEn,
            s.SocialFacebookUrl, s.SocialInstagramUrl, s.SocialTiktokUrl, s.SocialZaloUrl, s.SupportHoursJson,
            s.CodAllowedForStocked, s.CodAllowedForMadeToOrder, s.CodAllowedForCustom,
            s.CatalogDepositMode, s.DefaultCatalogDepositFixedVnd,
            s.MadeToOrderDepositMode, s.MadeToOrderDepositFixedVnd,
            s.SettingsVersion);
}
