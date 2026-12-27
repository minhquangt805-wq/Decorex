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
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterCustomerRequest req, CancellationToken ct)
    {
        var result = await _service.RegisterCustomerAsync(req, ct);
        return CreatedAtAction(nameof(Me), result);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest req, CancellationToken ct) =>
        Ok(await _service.LoginAsync(req, ct));

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout()
    {
        await _service.LogoutAsync();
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
    public async Task<ActionResult<UserProfileDto>> UpdateProfile([FromBody] UpdateProfileRequest req)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateProfileAsync(userId, req));
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _service.ChangePasswordAsync(userId, req);
        return NoContent();
    }

    [HttpPost("accept-seller-invitation")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthResponse>> AcceptSellerInvitation([FromBody] AcceptSellerInvitationRequest req, CancellationToken ct) =>
        Ok(await _service.AcceptSellerInvitationAsync(req, ct));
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

    [HttpPost("invite")]
    [ProducesResponseType(typeof(InviteSellerResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<InviteSellerResponse>> Invite([FromBody] InviteSellerRequest req, CancellationToken ct)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _service.InviteSellerAsync(ownerId, req, ct);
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
    public async Task<ActionResult<StoreSettingsDto>> GetSettings(CancellationToken ct) =>
        Ok(await _service.GetStoreSettingsAsync(ct));

    [HttpPut("store/settings")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<StoreSettingsDto>> UpdateSettings([FromBody] UpdateStoreSettingsRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateStoreSettingsAsync(sellerId, req, ct));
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

    [HttpGet("localities/provinces")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<ProvinceDto>>> GetProvinces([FromQuery] string? search, CancellationToken ct) =>
        Ok(await _service.GetProvincesAsync(search, ct));

    [HttpGet("localities/provinces/{provinceCode}/wards")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<WardDto>>> GetWards(string provinceCode, [FromQuery] string? search, CancellationToken ct) =>
        Ok(await _service.GetWardsByProvinceAsync(provinceCode, search, ct));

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
