using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[Tags("1. Identity & Authentication")]
public sealed class AuthController : ControllerBase
{
    private readonly IdentityAndStoreService _service;

    public AuthController(IdentityAndStoreService service) => _service = service;

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    [ProducesResponseType(typeof(RegisterCustomerResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RegisterCustomerResponse>> Register([FromBody] RegisterCustomerRequest req, CancellationToken ct)
    {
        var result = await _service.RegisterCustomerAsync(req, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponse>> VerifyEmail([FromBody] VerifyEmailRequest req, CancellationToken ct) =>
        Ok(await _service.VerifyEmailAsync(req, ct));

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    [ProducesResponseType(typeof(ResendVerificationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ResendVerificationResponse>> ResendVerification([FromBody] ResendVerificationRequest req, CancellationToken ct) =>
        Ok(await _service.ResendVerificationOtpAsync(req, ct));

    [HttpPost("password-reset/request")]
    [HttpPost("password-reset/resend")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<ActionResult<RequestPasswordResetOtpResponse>> RequestPasswordResetOtp([FromBody] RequestPasswordResetOtpRequest req, CancellationToken ct) =>
        Ok(await _service.RequestPasswordResetOtpAsync(req, ct));

    [HttpPost("password-reset/verify")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<ActionResult<VerifyPasswordResetOtpResponse>> VerifyPasswordResetOtp([FromBody] VerifyPasswordResetOtpRequest req, CancellationToken ct) =>
        Ok(await _service.VerifyPasswordResetOtpAsync(req, ct));

    [HttpPost("password-reset/complete")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<IActionResult> CompletePasswordResetOtp([FromBody] CompletePasswordResetOtpRequest req, CancellationToken ct)
    {
        await _service.CompletePasswordResetOtpAsync(req, ct);
        return NoContent();
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest req, CancellationToken ct) =>
        Ok(await _service.LoginAsync(req, ct));

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var sidRaw = User.FindFirstValue("sid");
        Guid? currentSid = Guid.TryParse(sidRaw, out var parsed) ? parsed : null;
        await _service.LogoutAsync(userId, currentSid, ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<UserProfileDto>> Me()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.GetProfileAsync(userId));
    }

    [HttpPut("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<UserProfileDto>> UpdateProfile([FromBody] UpdateProfileRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateProfileAsync(userId, req, ct));
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.ChangePasswordAsync(userId, req, ct);
        return NoContent();
    }

    [HttpPost("mfa/setup")]
    [Authorize]
    [ProducesResponseType(typeof(MfaSetupResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<MfaSetupResponse>> SetupMfa([FromBody] MfaSetupRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.SetupMfaAsync(userId, req, ct));
    }

    [HttpPost("mfa/confirm")]
    [Authorize]
    [ProducesResponseType(typeof(MfaConfirmResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<MfaConfirmResponse>> ConfirmMfa([FromBody] MfaConfirmRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ConfirmMfaAsync(userId, req, ct));
    }

    [HttpPost("mfa/disable")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DisableMfa([FromBody] MfaDisableRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.DisableMfaAsync(userId, req, ct);
        return NoContent();
    }

    [HttpPost("accept-seller-invitation")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthResponse>> AcceptSellerInvitation([FromBody] AcceptSellerInvitationRequest req, CancellationToken ct) =>
        Ok(await _service.AcceptSellerInvitationAsync(req, ct));

    [HttpGet("csrf-token")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CsrfTokenResponse), StatusCodes.Status200OK)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken([FromServices] Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken ?? string.Empty, "X-CSRF-TOKEN"));
    }

    [HttpGet("sessions")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<UserSessionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserSessionDto>>> ListSessions(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var sidRaw = User.FindFirstValue("sid");
        Guid? currentSid = Guid.TryParse(sidRaw, out var parsed) ? parsed : null;
        return Ok(await _service.ListUserSessionsAsync(userId, currentSid, ct));
    }

    [HttpPost("sessions/{sessionId:guid}/revoke")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeSession(Guid sessionId, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.RevokeUserSessionAsync(userId, sessionId, ct);
        return NoContent();
    }

    [HttpPost("sessions/revoke-all")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeAllSessions(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.RevokeAllUserSessionsAsync(userId, ct);
        return NoContent();
    }

    [HttpPost("change-email/request")]
    [Authorize]
    [ProducesResponseType(typeof(RequestEmailChangeResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<RequestEmailChangeResponse>> RequestEmailChange([FromBody] RequestEmailChangeRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.RequestEmailChangeAsync(userId, req, ct));
    }

    [HttpPost("change-email/confirm")]
    [Authorize]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthResponse>> ConfirmEmailChange([FromBody] ConfirmEmailChangeRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ConfirmEmailChangeAsync(userId, req, ct));
    }

    [HttpPost("close-account")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> CloseAccount([FromBody] CloseAccountRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.CloseAccountAsync(userId, req, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/owner/sellers")]
[Authorize(Policy = AppPolicies.OwnerOnly)]
[Tags("2. Owner Account Administration")]
public sealed class OwnerSellersController : ControllerBase
{
    private readonly IdentityAndStoreService _service;

    public OwnerSellersController(IdentityAndStoreService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SellerAccountSummaryDto>>> List(CancellationToken ct) =>
        Ok(await _service.ListSellersAsync(ct));

    [HttpGet("invitations")]
    public async Task<ActionResult<IReadOnlyList<SellerInvitationSummaryDto>>> ListInvitations(CancellationToken ct) =>
        Ok(await _service.ListSellerInvitationsAsync(ct));

    [HttpPost("invite")]
    [ProducesResponseType(typeof(InviteSellerResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<InviteSellerResponse>> Invite([FromBody] InviteSellerRequest req, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _service.InviteSellerAsync(ownerId, req, ct);
        return StatusCode(StatusCodes.Status201Created, res);
    }

    [HttpPost("invitations/{invitationId:guid}/revoke")]
    public async Task<IActionResult> RevokeInvitation(Guid invitationId, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.RevokeSellerInvitationAsync(ownerId, invitationId, ct);
        return NoContent();
    }

    [HttpPost("invitations/{invitationId:guid}/resend")]
    [ProducesResponseType(typeof(InviteSellerResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<InviteSellerResponse>> ResendInvitation(Guid invitationId, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _service.ResendSellerInvitationAsync(ownerId, invitationId, ct);
        return StatusCode(StatusCodes.Status201Created, res);
    }

    [HttpPost("{sellerUserId}/lock")]
    public async Task<IActionResult> Lock(string sellerUserId, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.SetSellerActiveStatusAsync(ownerId, sellerUserId, isActive: false, ct);
        return NoContent();
    }

    [HttpPost("{sellerUserId}/unlock")]
    public async Task<IActionResult> Unlock(string sellerUserId, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.SetSellerActiveStatusAsync(ownerId, sellerUserId, isActive: true, ct);
        return NoContent();
    }

    [HttpPut("{sellerUserId}/capabilities")]
    [ProducesResponseType(typeof(SellerCapabilitiesDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SellerCapabilitiesDto>> UpdateCapabilities(
        string sellerUserId, [FromBody] UpdateSellerCapabilitiesRequest req, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateSellerCapabilitiesAsync(ownerId, sellerUserId, req, ct));
    }
}

[ApiController]
[Route("api/v1")]
[Tags("3. Store Configuration & Onboarding")]
public sealed class StoreConfigController : ControllerBase
{
    private readonly IdentityAndStoreService _service;

    public StoreConfigController(IdentityAndStoreService service) => _service = service;

    [HttpGet("store/settings")]
    [AllowAnonymous]
    public async Task<ActionResult<StoreSettingsDto>> GetSettings(CancellationToken ct)
    {
        var settings = await _service.GetStoreSettingsAsync(ct);
        // The pickup address is operational/internal, distinct from explicitly public contact information.
        if (!User.IsInRole(AppRoles.Seller) && !User.IsInRole(AppRoles.Owner))
            settings = settings with { PickupAddressLine = null, PickupProvinceCode = null, PickupWardCode = null };
        return Ok(settings);
    }

    [HttpPut("store/settings")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<StoreSettingsDto>> UpdateSettings([FromBody] UpdateStoreSettingsRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateStoreSettingsAsync(sellerId, req, ct));
    }

    [HttpPost("store/integrations/rotate-config")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(RotateProviderConfigResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<RotateProviderConfigResponse>> RotateProviderConfig([FromBody] RotateProviderConfigRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.RotateProviderConfigAsync(sellerId, req, ct));
    }

    [HttpGet("onboarding/checklist")]
    [Authorize]
    public async Task<ActionResult<OnboardingChecklistDto>> GetOnboardingChecklist(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller
            : User.IsInRole(AppRoles.Owner) ? AppRoles.Owner
            : AppRoles.Customer;
        return Ok(await _service.GetOnboardingChecklistAsync(userId, role, ct));
    }
}

[ApiController]
[Route("api/v1")]
[Tags("4. Vietnam Two-Tier Localities & Addresses")]
public sealed class LocalitiesAndAddressesController : ControllerBase
{
    private readonly IdentityAndStoreService _service;

    public LocalitiesAndAddressesController(IdentityAndStoreService service) => _service = service;

    [HttpGet("localities/meta")]
    [AllowAnonymous]
    public async Task<ActionResult<LocalityCatalogMetaDto>> GetLocalityMeta(CancellationToken ct) =>
        Ok(await _service.GetLocalityMetaAsync(ct));

    [HttpGet("localities/provinces")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<ProvinceDto>>> GetProvinces([FromQuery] string? search, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        Ok(await _service.GetProvincesAsync(search, limit, ct));

    [HttpGet("localities/provinces/{provinceCode}/wards")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<WardDto>>> GetWards(string provinceCode, [FromQuery] string? search, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        Ok(await _service.GetWardsByProvinceAsync(provinceCode, search, limit, ct));

    [HttpGet("addresses")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<IReadOnlyList<CustomerAddressDto>>> GetMyAddresses(CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.GetCustomerAddressesAsync(customerId, ct));
    }

    [HttpPost("addresses")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(CustomerAddressDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomerAddressDto>> AddMyAddress([FromBody] UpsertCustomerAddressRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var created = await _service.AddCustomerAddressAsync(customerId, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpDelete("addresses/{addressId:guid}")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<IActionResult> DeleteMyAddress(Guid addressId, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.DeleteCustomerAddressAsync(customerId, addressId, ct);
        return NoContent();
    }
}
