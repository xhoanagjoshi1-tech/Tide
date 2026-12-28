using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tide.Cloud.Data;

namespace Tide.Cloud.Services;

// Keeps suspended accounts out, both at sign-in and when an existing cookie is revalidated, and notes when
// each person last signed in.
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

    // Every way of signing in ends here.
    public override async Task SignInWithClaimsAsync(IdentityUser user, AuthenticationProperties? authenticationProperties, IEnumerable<Claim> additionalClaims)
    {
        await base.SignInWithClaimsAsync(user, authenticationProperties, additionalClaims);
        var profile = await db.ProfileAsync(user.Id);
        profile.LastSignInAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    Task<bool> IsSuspendedAsync(IdentityUser user) => db.UserProfiles.AnyAsync(x => x.UserId == user.Id && x.Suspended);
}
