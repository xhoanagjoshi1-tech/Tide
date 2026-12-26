using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tide.Cloud.Data;

namespace Tide.Cloud.Services;

// Keeps suspended accounts out, both at sign-in and when an existing cookie is revalidated.
public sealed class TideSignInManager(
    UserManager<IdentityUser> users,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<IdentityUser> claimsFactory,
    IOptions<IdentityOptions> options,
    ILogger<SignInManager<IdentityUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<IdentityUser> confirmation,
    ApplicationDbContext db) : SignInManager<IdentityUser>(users, contextAccessor, claimsFactory, options, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(IdentityUser user) =>
        await base.CanSignInAsync(user) && !await IsSuspendedAsync(user);

    public override async Task<IdentityUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
    {
        var user = await base.ValidateSecurityStampAsync(principal);
        return user is null || await IsSuspendedAsync(user) ? null : user;
    }

    Task<bool> IsSuspendedAsync(IdentityUser user) => db.UserProfiles.AnyAsync(x => x.UserId == user.Id && x.Suspended);
}
