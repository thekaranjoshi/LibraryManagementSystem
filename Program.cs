using LibraryManagementSystem.Components;
using LibraryManagementSystem.Data;
using LibraryManagementSystem.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

// Fines and fees are in rupees, whatever the server's own language settings are.
var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
culture.NumberFormat.CurrencySymbol = "₹";
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

var builder = WebApplication.CreateBuilder(args);

// Hosts such as Render tell the app which port to listen on.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// --- Authentication / authorization ---
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });

builder.Services.AddAuthorizationCore();
builder.Services.AddHttpContextAccessor();

// Custom provider: reads the cookie during prerender, persists it into the
// interactive circuit so refreshes keep the user signed in.
builder.Services.AddScoped<LibrarianAuthenticationStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp =>
    sp.GetRequiredService<LibrarianAuthenticationStateProvider>());

// Fixed demo credentials (used by the /account/login form endpoint).
builder.Services.AddScoped<ILibrarianCredentialStore, FixedLibrarianCredentialStore>();

builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IAuthorService, AuthorService>();
builder.Services.AddScoped<IBookService, BookService>();
builder.Services.AddScoped<IMemberService, MemberService>();
builder.Services.AddScoped<IMembershipTypeService, MembershipTypeService>();
builder.Services.AddScoped<IMembershipService, MembershipService>();
builder.Services.AddScoped<ILoanService, LoanService>();
builder.Services.AddScoped<IReservationService, ReservationService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' was not found. " +
        "Set it in user-secrets for local development.");
connectionString = HostingSetup.ToNpgsql(connectionString);

// Services use a factory so each operation gets a fresh context (safe in Blazor
// circuits). The scoped registration is kept for EF tooling/migrations.
builder.Services.AddDbContextFactory<LibraryDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddDbContext<LibraryDbContext>(options =>
    options.UseNpgsql(connectionString));

if (builder.Configuration.GetValue<bool>("Demo:ResetOnStart"))
{
    builder.Services.AddHostedService<DailyDemoReset>();
}

var app = builder.Build();

await app.PrepareDatabaseAsync();

// Behind a hosting proxy that terminates HTTPS, trust its forwarded headers.
if (app.Configuration.GetValue<bool>("Hosting:BehindProxy"))
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    };
    forwarded.KnownNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

// --- HTTP request pipeline ---
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// Required so the auth cookie is read into HttpContext.User on every request.
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Signed-in librarians should never see the login page (even via direct URL).
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        && context.User.Identity?.IsAuthenticated == true)
    {
        context.Response.Redirect("/");
        return;
    }
    await next(context);
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// --- Auth endpoints ---
// A plain HTML form POST is a real browser request, so the cookie is written
// to the browser's response (unlike an HttpClient call from inside a circuit).
app.MapPost("/account/login", async (
    HttpContext context,
    ILibrarianCredentialStore credentials,
    IAntiforgery antiforgery) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.Redirect("/login?expired=1");

    var form = await context.Request.ReadFormAsync();
    var username = form["username"].ToString().Trim(); // trim only username
    var password = form["password"].ToString();        // password exact match
    // Sanitize on receipt so an open redirect can never be echoed back to the form.
    var requestedUrl = form["returnUrl"].ToString();
    var returnUrl = IsLocalUrl(requestedUrl) ? requestedUrl : string.Empty;

    if (!credentials.IsValid(username, password))
    {
        var errorUrl = returnUrl.Length == 0
            ? "/login?error=1"
            : $"/login?error=1&returnUrl={Uri.EscapeDataString(returnUrl)}";
        return Results.Redirect(errorUrl);
    }

    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, username),
        new(ClaimTypes.Role, "Librarian")
    };

    var identity = new ClaimsIdentity(
        claims, CookieAuthenticationDefaults.AuthenticationScheme);

    await context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity));

    return Results.Redirect(IsLocalUrl(returnUrl) ? returnUrl : "/");
});

app.MapPost("/account/logout", async (HttpContext context, IAntiforgery antiforgery) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.Redirect("/");

    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
});

// Cheap liveness check for hosts and uptime monitors; does not touch the database.
app.MapMethods("/healthz", new[] { "GET", "HEAD" }, () => Results.Text("ok"));

// --- Demo JSON endpoint ---
app.MapGet("/api/categories", async (ICategoryService categories) =>
    Results.Ok(await categories.GetAllAsync()));

app.Run();

static bool IsLocalUrl(string? url)
{
    if (string.IsNullOrWhiteSpace(url)) return false;

    url = url.Trim();

    if (url.StartsWith("//") || url.StartsWith("/\\")) return false;
    if (url.Contains('\r') || url.Contains('\n')) return false;
    if (Uri.TryCreate(url, UriKind.Absolute, out _)) return false;

    return url.StartsWith('/');
}
