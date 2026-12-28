using Microsoft.AspNetCore.DataProtection;

namespace Tide.Cloud.Services;

// Portal:Folder holds everything that must outlive a restart or a new version of the portal: settings.json
// with the secrets, the database, the keys that keep people signed in, and the backups.
public static class PortalFolder
{
    public static void Add(WebApplicationBuilder builder)
    {
        if (builder.Configuration["Portal:Folder"] is not { Length: > 0 } text) return;
        var folder = Directory.CreateDirectory(text).FullName;
        var database = Path.Combine(folder, "portal.db");
        builder.Configuration
            .AddInMemoryCollection([new("ConnectionStrings:DefaultConnection", $"Data Source={database}")])
            .AddJsonFile(Path.Combine(folder, "settings.json"), optional: true)
            .AddEnvironmentVariables();

        // The fixed name matters: otherwise the keys belong to the folder the program runs from.
        var keys = builder.Services.AddDataProtection().SetApplicationName("Tide.Cloud").PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(folder, "keys")));
        if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi();

        builder.Services.AddSingleton(services => new Backups(database, Path.Combine(folder, "backups"),
            services.GetRequiredService<TimeProvider>(), services.GetRequiredService<ILogger<Backups>>()));
        builder.Services.AddHostedService(services => services.GetRequiredService<Backups>());
    }
}
