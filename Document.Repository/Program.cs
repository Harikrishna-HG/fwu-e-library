using System.Net;
using System.Threading.RateLimiting;
using Document.Repository.Data;
using Document.Repository.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

// Two 50MB PDFs per submission. Kestrel and IIS both default to about 30MB, which would
// reject files FileService allows. web.config carries the same number for IIS.
const long MaxRequestBytes = 100 * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Connection string 'DefaultConnection' not found. Set ConnectionStrings__DefaultConnection.");
}

// Password reset and confirmation links are built from the Host header, so an open host
// list lets an attacker have the app email links that point at their own site.
var allowedHosts = builder.Configuration["AllowedHosts"];
if (!isDevelopment && (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Split(';').Any(h => h.Trim() == "*")))
{
    throw new InvalidOperationException("AllowedHosts must list this site's host names, for example library.example.edu.np.");
}

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString, sqlOptions =>
    {
        sqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(30),
            errorNumbersToAdd: null);
    }));

if (isDevelopment)
{
    builder.Services.AddDatabaseDeveloperPageExceptionFilter();
}

// Configure Identity with strong password requirements
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    // Password settings
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequiredLength = 8;
    options.Password.RequiredUniqueChars = 4;

    // Lockout settings
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;

    // User settings
    options.User.RequireUniqueEmail = true;

    // Development usually has no SMTP server, so requiring confirmation there would leave
    // every newly registered account unable to sign in.
    options.SignIn.RequireConfirmedAccount = !isDevelopment;
    options.SignIn.RequireConfirmedEmail = !isDevelopment;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders()
.AddDefaultUI();

// HTTPS-only cookies everywhere except Development, where the "http" launch
// profile has no HTTPS endpoint and antiforgery throws on every page with a form.
var cookieSecurePolicy = isDevelopment
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromHours(2);
    options.SlidingExpiration = true;
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
});

// Keys that protect login cookies and emailed links. If they are lost, everyone is signed out.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("fwu-e-library");
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    dataProtection.PersistKeysToFileSystem(
        Directory.CreateDirectory(Path.GetFullPath(keysPath, builder.Environment.ContentRootPath)));
}

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = MaxRequestBytes);
builder.Services.Configure<IISServerOptions>(options => options.MaxRequestBodySize = MaxRequestBytes);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = MaxRequestBytes);

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.SecurePolicy = cookieSecurePolicy;
});

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
});

builder.Services.AddRazorPages();
builder.Services.AddControllersWithViews(options =>
{
    // Add global anti-forgery filter
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.AddSingleton<FileStorage>();
builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<ICollegeScopeProvider, CollegeScopeProvider>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

if (isDevelopment && string.IsNullOrWhiteSpace(builder.Configuration["Email:Host"]))
{
    builder.Services.AddTransient<IEmailSender, DevelopmentEmailSender>();
}
else
{
    // Fails at startup when settings are missing: without email nobody can confirm an account.
    builder.Services.AddOptions<EmailOptions>()
        .BindConfiguration("Email")
        .ValidateDataAnnotations()
        .ValidateOnStart();
    builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
}

// Only listed proxies may set the client IP and scheme. Loopback is trusted by default,
// which covers IIS and a proxy on the same machine.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    foreach (var proxy in builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
    {
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    }

    foreach (var network in builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});

// Rate limiting, per client IP. A campus network can put many people behind one IP, so
// both limits are configurable; account lockout covers guessing against a single account.
var requestsPerMinute = builder.Configuration.GetValue("RateLimiting:RequestsPerMinute", 300);
var accountPostsPerMinute = builder.Configuration.GetValue("RateLimiting:AccountPostsPerMinute", 30);
string[] throttledAccountPages =
[
    "/Identity/Account/Login",
    "/Identity/Account/LoginWith2fa",
    "/Identity/Account/LoginWithRecoveryCode",
    "/Identity/Account/Register",
    "/Identity/Account/ForgotPassword",
    "/Identity/Account/ResetPassword",
    "/Identity/Account/ResendEmailConfirmation"
];

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    options.AddPolicy("per-ip", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(httpContext), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = requestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        var path = httpContext.Request.Path.Value?.TrimEnd('/');
        return HttpMethods.IsPost(httpContext.Request.Method)
            && throttledAccountPages.Contains(path, StringComparer.OrdinalIgnoreCase)
            ? RateLimitPartition.GetFixedWindowLimiter(ClientIp(httpContext), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = accountPostsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            })
            : RateLimitPartition.GetNoLimiter("unlimited");
    });
});

var app = builder.Build();

app.UseForwardedHeaders();

// Written as the response starts, so they also survive the exception handler, which
// clears any headers set earlier.
app.Use(async (context, next) =>
{
    var isIdentityPage = context.Request.Path.StartsWithSegments("/Identity");

    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        // SAMEORIGIN, not DENY: the in-app PDF viewers (the #pdfModal iframe and
        // the notice <embed>) frame our own PDFs. DENY - and frame-ancestors
        // 'none' below - made the browser refuse to render them, so the modal
        // opened blank. Same-origin framing still blocks clickjacking.
        headers["X-Frame-Options"] = "SAMEORIGIN";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";

        if (!isIdentityPage)
        {
            headers["Content-Security-Policy"] =
                "default-src 'self'; " +
                "script-src 'self' 'unsafe-inline' 'unsafe-eval'; " +
                "style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data: https:; " +
                "font-src 'self' data:; " +
                "connect-src 'self'; " +
                "frame-ancestors 'self';";
        }

        return Task.CompletedTask;
    });

    await next();
});

if (isDevelopment)
{
    app.UseMigrationsEndPoint();
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/HttpStatus/{0}");

// Ahead of the HTTPS redirect, because load balancers usually probe over plain HTTP.
// "live" says the process is up; "ready" also needs the database.
app.UseHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.UseHealthChecks("/health/ready");

app.UseHttpsRedirection();
app.UseResponseCompression();

// MapStaticAssets() only knows files that existed at build time, so folders written at
// runtime are served from disk. Placed before UseRouting() so these files do not spend
// the per-IP request budget. Project PDFs in /uploads are deliberately absent: they go
// through FilesController, which checks who may read them.
var storage = app.Services.GetRequiredService<FileStorage>();
foreach (var uploadFolder in new[] { "uploads/thumbnails", "notice", "SliderImages", "images/user" })
{
    // PhysicalFileProvider needs the folder to exist.
    var folderPath = Directory.CreateDirectory(Path.Combine(storage.RootPath, uploadFolder)).FullName;
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(folderPath),
        RequestPath = "/" + uploadFolder
    });
}

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

// Static assets are fingerprinted and served straight from the build
// output, so they are excluded from the per-IP budget - otherwise a
// single page view spends 6-7 of the 300 permitted requests on CSS,
// JS and fonts.
app.MapStaticAssets().DisableRateLimiting();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets()
    .RequireRateLimiting("per-ip");

app.MapRazorPages().RequireRateLimiting("per-ip");

using (var scope = app.Services.CreateScope())
{
    try
    {
        await RoleSeeder.SeedAsync(scope.ServiceProvider, app.Configuration, app.Logger);
    }
    catch (Exception ex)
    {
        // Keep running: /health/ready reports the database problem.
        app.Logger.LogError(ex, "Seeding roles failed. Check the database connection and that migrations have been applied.");
    }
}

app.Run();
