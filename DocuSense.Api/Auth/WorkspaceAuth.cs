using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;

namespace DocuSense.Api.Auth;

public static class WorkspaceAuth
{
    public static string OwnerId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Google account identifier missing.");

    public static void AddWorkspaceAuth(this WebApplicationBuilder builder)
    {
        var google = builder.Configuration.GetSection("Authentication:Google");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "DocuSense.Session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
                options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
            })
            .AddGoogle(options =>
            {
                options.ClientId = google["ClientId"] ?? throw new InvalidOperationException("Set Google ClientId.");
                options.ClientSecret = google["ClientSecret"] ?? throw new InvalidOperationException("Set Google ClientSecret.");
                options.SaveTokens = false;
                // The Google callback is a top-level GET. Lax supports the local HTTP profile.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = builder.Environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            });
        builder.Services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }

    public static void UseWorkspaceAuth(this WebApplication app)
    {
        var home = app.Configuration["Workspace:UiHome"]
            ?? throw new InvalidOperationException("Set Workspace:UiHome to your Angular overview URL.");
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.Headers.CacheControl = "no-store";
                // Same-origin SPA, no cross-origin CORS policy. Browsers cannot set
                // a custom header cross-origin without a successful preflight.
                var method = context.Request.Method;
                if (!(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
                    && context.Request.Headers["X-DocuSense-Request"] != "1")
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            await next();
        });
        app.MapGet("/api/auth/login", () => Results.Challenge(
            new AuthenticationProperties { RedirectUri = home },
            new[] { GoogleDefaults.AuthenticationScheme })).AllowAnonymous();
        app.MapGet("/api/auth/session", (ClaimsPrincipal user) =>
        {
            var authenticated = user.Identity?.IsAuthenticated == true;
            return Results.Ok(new { authenticated, name = authenticated ? user.Identity?.Name : null });
        }).AllowAnonymous();
        app.MapGet("/api/auth/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            ownerId = user.OwnerId(), name = user.Identity?.Name
        })).RequireAuthorization();
        app.MapPost("/api/auth/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();
    }
}
