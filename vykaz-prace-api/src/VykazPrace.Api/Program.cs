using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Fonts;
using Serilog;
using Serilog.Events;
using Serilog.Context;
using Serilog.Formatting.Json;
using VykazPrace.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .WriteTo.Console(new JsonFormatter(renderMessage: true)));
builder.Services.AddOpenApi();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddSingleton(TimeProvider.System);
if (builder.Configuration["ReverseProxy:Network"] is { } proxyNetwork)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxyNetwork));
    });
}
builder.Services.AddDbContext<AppDb>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Database")
        ?? throw new InvalidOperationException("Chybí ConnectionStrings__Database.")));
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddDataProtection().SetApplicationName("VykazPrace")
    .PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["DataProtection:Path"]
        ?? Path.Combine(builder.Environment.ContentRootPath, "runtime-data", "keys")));
(bool SecureName, CookieSecurePolicy Policy) CookieSettings()
{
    var allowLocalHttp = builder.Configuration.GetValue<bool>("Authentication:AllowLocalHttp");
    var secureName = !allowLocalHttp && !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
    var policy = allowLocalHttp ? CookieSecurePolicy.SameAsRequest
        : secureName ? CookieSecurePolicy.Always : CookieSecurePolicy.None;
    return (secureName, policy);
}
builder.Services.AddAntiforgery(options =>
{
    var (secureCookies, cookieSecurePolicy) = CookieSettings();
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = secureCookies ? "__Host-vykaz-csrf" : "vykaz-csrf";
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    var (secureCookies, cookieSecurePolicy) = CookieSettings();
    options.Cookie.Name = secureCookies ? "__Host-vykaz-auth" : "vykaz-auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = async context =>
    {
        var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var stamp = context.Principal?.FindFirstValue("stamp");
        var role = context.Principal?.FindFirstValue(ClaimTypes.Role);
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDb>();
        if (!Guid.TryParse(id, out var userId) || !Guid.TryParse(stamp, out var securityStamp) ||
            string.IsNullOrEmpty(role) ||
            !await db.Users.AnyAsync(user => user.Id == userId && user.Active &&
                user.SecurityStamp == securityStamp && user.Role == role))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        }
    };
});
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SuperAdmin", policy => policy.RequireRole("SuperAdmin"));
    options.AddPolicy("Controller", policy => policy.RequireRole("Controller"));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = DataRecoveryBundleArchive.MaxRequestBytes);

var app = builder.Build();
GlobalFontSettings.FontResolver ??= new NotoFontResolver();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    app.Logger.LogInformation("Applying database migrations");
    await db.Database.MigrateAsync();
    app.Logger.LogInformation("Database migrations completed");
    var username = builder.Configuration["Bootstrap:Username"]?.Trim().ToLowerInvariant();
    if (username is null)
    {
        if (!await db.Users.AnyAsync(user => user.Role == "SuperAdmin" && user.Active))
            throw new InvalidOperationException("Pro první spuštění nastavte Bootstrap__Username a Bootstrap__Password.");
    }
    else
    {
        if (!Validation.UsernamePattern().IsMatch(username))
            throw new InvalidOperationException("Bootstrap__Username musí mít 3–100 znaků a-z, 0-9, ._-.");
        var bootstrapUser = await db.Users.SingleOrDefaultAsync(user => user.Username == username);
        if (bootstrapUser is null)
        {
            var password = builder.Configuration["Bootstrap:Password"];
            if (Validation.Password(password) is not null)
                throw new InvalidOperationException("Pro první spuštění nastavte Bootstrap__Password (12–256 znaků).");
            var user = new AppUser
            {
                Id = Guid.NewGuid(), Username = username, DisplayName = "Superadministrátor", Role = "SuperAdmin"
            };
            user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>().HashPassword(user, password!);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            app.Logger.LogInformation("Initial superadministrator created with ID {UserId}", user.Id);
        }
        else if (bootstrapUser.Role != "SuperAdmin" || !bootstrapUser.Active)
        {
            bootstrapUser.Role = "SuperAdmin";
            bootstrapUser.Active = true;
            bootstrapUser.SecurityStamp = Guid.NewGuid();
            await db.SaveChangesAsync();
            app.Logger.LogInformation("Configured superadministrator account synchronized with ID {UserId}", bootstrapUser.Id);
        }
    }
}

app.UseExceptionHandler();
app.UseForwardedHeaders();
app.UseSerilogRequestLogging(options =>
{
    options.GetLevel = (context, _, exception) => exception is not null || context.Response.StatusCode >= 500
        ? LogEventLevel.Error
        : context.Response.StatusCode >= 400 ? LogEventLevel.Warning
        : context.Request.Path == "/health" ? LogEventLevel.Debug : LogEventLevel.Information;
    options.EnrichDiagnosticContext = (diagnostic, context) =>
    {
        diagnostic.Set("RequestId", context.TraceIdentifier);
        diagnostic.Set("ClientIp", context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        diagnostic.Set("ActorId", context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous");
    };
});
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["Cache-Control"] = "no-store";
    context.Response.Headers["X-Request-ID"] = context.TraceIdentifier;
    var isDataRecoveryUpload = context.Request.Path.StartsWithSegments("/api/admin/data/import") &&
                               HttpMethods.IsPost(context.Request.Method);
    var isProfilePhotoUpload = context.Request.Path.Equals("/api/auth/photo", StringComparison.Ordinal) &&
                               HttpMethods.IsPut(context.Request.Method);
    var maximumRequestBytes = isDataRecoveryUpload ? DataRecoveryBundleArchive.MaxRequestBytes
        : isProfilePhotoUpload ? ProfilePhotoValidator.MaxRequestBytes : 32_768;
    if (context.Request.ContentLength > maximumRequestBytes)
    {
        context.Response.StatusCode = 413;
        return;
    }
    if (isDataRecoveryUpload &&
        context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } requestSize)
        requestSize.MaxRequestBodySize = DataRecoveryBundleArchive.MaxRequestBytes;
    if (isProfilePhotoUpload &&
        context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } photoRequestSize)
        photoRequestSize.MaxRequestBodySize = ProfilePhotoValidator.MaxRequestBytes;
    await next();
});
app.UseAuthentication();
app.Use(async (context, next) =>
{
    using var requestId = LogContext.PushProperty("RequestId", context.TraceIdentifier);
    using var clientIp = LogContext.PushProperty("ClientIp", context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    await next();
});
app.UseAuthorization();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") &&
        !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
    {
        try
        {
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            await Results.Problem(statusCode: 400, title: "Platnost bezpečnostního tokenu vypršela. Obnovte stránku.")
                .ExecuteAsync(context);
            return;
        }
    }
    await next();
});
app.MapGet("/health", async (AppDb db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));
app.MapGet("/api/auth/csrf", (IAntiforgery antiforgery, HttpContext context) =>
    Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken }));
app.MapPost("/api/auth/login", async (LoginInput input, AppDb db, IPasswordHasher<AppUser> hasher, HttpContext context, AuditLog audit) =>
{
    if (string.IsNullOrWhiteSpace(input.Username) || input.Username.Length > 100 ||
        input.Password is null || input.Password.Length > 256)
    {
        audit.LoginRejected();
        return Validation.Error("Neplatné přihlašovací údaje.", 401);
    }
    var username = input.Username.Trim().ToLowerInvariant();
    var user = await db.Users.SingleOrDefaultAsync(user => user.Username == username && user.Active);
    // Verify a dummy hash as well so unknown accounts do not take a fast path.
    var candidate = user ?? new AppUser();
    var hash = user?.PasswordHash ?? DummyPassword.Hash;
    var verification = hasher.VerifyHashedPassword(candidate, hash, input.Password);
    if (verification == PasswordVerificationResult.Failed || user is null)
    {
        audit.LoginRejected();
        return Validation.Error("Neplatné přihlašovací údaje.", 401);
    }
    if (verification == PasswordVerificationResult.SuccessRehashNeeded)
    {
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        await db.SaveChangesAsync();
    }
    await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Username),
        new Claim(ClaimTypes.Role, user.Role),
        new Claim("stamp", user.SecurityStamp.ToString())
    ], CookieAuthenticationDefaults.AuthenticationScheme)));
    audit.Record("LoginSucceeded", user.Id);
    return Results.Ok(UserView.From(user));
}).RequireRateLimiting("login");
app.MapPost("/api/auth/logout", async (HttpContext context, AuditLog audit) =>
{
    audit.Record("Logout", context.User.UserId());
    await context.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization();
app.MapGet("/api/auth/me", async (ClaimsPrincipal principal, AppDb db) =>
    UserView.From(await db.Users.SingleAsync(user => user.Id == principal.UserId()))).RequireAuthorization();
app.MapGet("/api/auth/photo", async (ClaimsPrincipal principal, AppDb db) =>
{
    var user = await db.Users.AsNoTracking().SingleAsync(user => user.Id == principal.UserId());
    return user.ProfilePhoto is null || user.ProfilePhotoContentType is null
        ? Results.NotFound()
        : Results.File(user.ProfilePhoto, user.ProfilePhotoContentType);
}).RequireAuthorization();
app.MapPut("/api/auth/photo", async (HttpRequest request, ClaimsPrincipal principal, AppDb db,
    CancellationToken cancellationToken) =>
{
    var form = await request.ReadFormAsync(cancellationToken);
    if (form.Files.Count != 1 || form.Files[0].Length is 0 or > ProfilePhotoValidator.MaxBytes)
        return Validation.Error("Vyberte jeden obrázek JPG nebo PNG do 2 MiB.");
    var file = form.Files[0];
    if (file.ContentType is not ("image/jpeg" or "image/png"))
        return Validation.Error("Podporovány jsou pouze obrázky JPG a PNG.");
    await using var input = file.OpenReadStream();
    using var output = new MemoryStream((int)file.Length);
    await input.CopyToAsync(output, cancellationToken);
    if (output.Length != file.Length ||
        !ProfilePhotoValidator.TryGetContentType(output.GetBuffer().AsSpan(0, (int)output.Length), out var contentType) ||
        contentType != file.ContentType)
        return Validation.Error("Soubor není platný obrázek JPG nebo PNG.");
    var user = await db.Users.SingleAsync(user => user.Id == principal.UserId(), cancellationToken);
    user.ProfilePhoto = output.ToArray();
    user.ProfilePhotoContentType = contentType;
    await db.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
}).RequireAuthorization();
app.MapDelete("/api/auth/photo", async (ClaimsPrincipal principal, AppDb db, CancellationToken cancellationToken) =>
{
    var user = await db.Users.SingleAsync(user => user.Id == principal.UserId(), cancellationToken);
    user.ProfilePhoto = null;
    user.ProfilePhotoContentType = null;
    await db.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
}).RequireAuthorization();
app.MapPost("/api/auth/password", async (PasswordInput input, ClaimsPrincipal principal, AppDb db,
    IPasswordHasher<AppUser> hasher, HttpContext context, AuditLog audit) =>
{
    if (Validation.Password(input.NewPassword) is { } error) return Validation.Error(error);
    var user = await db.Users.SingleAsync(user => user.Id == principal.UserId());
    if (input.CurrentPassword is null || input.CurrentPassword.Length > 256 ||
        hasher.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
        return Validation.Error("Současné heslo není správné.", 400);
    user.PasswordHash = hasher.HashPassword(user, input.NewPassword!);
    user.SecurityStamp = Guid.NewGuid();
    await db.SaveChangesAsync();
    audit.Record("OwnPasswordChanged", user.Id);
    await context.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization().RequireRateLimiting("login");

app.MapAdministration();
app.MapWorkEntries();
app.MapReports();
app.MapDataRecovery();
if (app.Environment.IsDevelopment()) app.MapOpenApi().RequireAuthorization("SuperAdmin");
app.Run();

public partial class Program;

static class DummyPassword
{
    public static readonly string Hash = new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString());
}
