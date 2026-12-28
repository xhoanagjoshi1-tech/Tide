using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;
using Tide.Cloud.Services;

// Numbers and dates the Albanian way, on any server.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("sq-AL");

var builder = WebApplication.CreateBuilder(args);
PortalFolder.Add(builder);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    options.SignIn.RequireConfirmedAccount = true;
    options.Password.RequiredLength = 12;
    options.Lockout.MaxFailedAccessAttempts = 5;
})
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager<TideSignInManager>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Login";
    options.LogoutPath = "/Logout";
    options.AccessDeniedPath = "/Account";
});
// How long a suspended account can keep using a session that was already open.
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));
GoogleSignIn.Add(builder);
RequestLimits.Add(builder);

// The founders' dashboard: the Admin role, or a confirmed address listed in the settings.
var founders = (builder.Configuration["Founders:Emails"] ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
builder.Services.AddAuthorizationBuilder().AddPolicy("Founder", policy => policy.RequireAssertion(context =>
    context.User.IsInRole("Admin") || founders.Contains(context.User.FindFirstValue(ClaimTypes.Email), StringComparer.OrdinalIgnoreCase)));

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<PlanCatalog>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ConnectCodes>();
builder.Services.AddSingleton<PendingSignUp>();
builder.Services.AddTransient<IEmailSender, TideEmailSender>();
builder.Services.AddHttpClient();
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
builder.Services.AddRazorPages();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    if (scope.ServiceProvider.GetService<Backups>() is { } backups && (await db.Database.GetPendingMigrationsAsync()).Any()) backups.MakeBeforeChange();
    await db.Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
PublicAddress.Use(app);
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
// A page that is missing, or that someone asked for too often, still answers in words. Tide and Paddle read only the number.
app.UseWhen(http => !http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/webhooks"),
    pages => pages.UseStatusCodePagesWithReExecute("/Error"));

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "tide-cloud" }));
BillingEndpoints.Map(app);
DeviceEndpoints.Map(app);
app.MapRazorPages();

await SeedAdminAsync(app.Services, app.Configuration, app.Logger);

app.Run();

static async Task SeedAdminAsync(IServiceProvider services, IConfiguration config, ILogger logger)
{
    var email = config["BootstrapAdmin:Email"];
    var password = config["BootstrapAdmin:Password"];
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;
    using var scope = services.CreateScope();
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
    if (!await roles.RoleExistsAsync("Admin")) await roles.CreateAsync(new IdentityRole("Admin"));
    var user = await users.FindByEmailAsync(email);
    if (user is null)
    {
        user = new IdentityUser { Email = email, UserName = email, EmailConfirmed = true };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded) { logger.LogError("Could not create bootstrap admin: {Errors}", string.Join("; ", result.Errors.Select(x => x.Code))); return; }
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ProfileAsync(user.Id);
    }
    if (!await users.IsInRoleAsync(user, "Admin")) await users.AddToRoleAsync(user, "Admin");
}

// Lets the test project start the site.
public partial class Program;
