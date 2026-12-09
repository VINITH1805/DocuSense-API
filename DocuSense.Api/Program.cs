using DocuSense.Api.Auth;
using DocuSense.Api.Services;
using Npgsql;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Neon")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Neon.");

var apiKey = builder.Configuration["Gemini:ApiKey"]
    ?? throw new InvalidOperationException("Set Gemini:ApiKey.");

foreach (var name in new[] { "ConnectionStrings:Neon", "Authentication:Google:ClientId",
    "Authentication:Google:ClientSecret", "Gemini:ApiKey", "Gemini:GenerationModel" })
    if (string.IsNullOrWhiteSpace(builder.Configuration[name]))
        throw new InvalidOperationException($"Set {name}.");

if (!Uri.TryCreate(builder.Configuration["Workspace:UiHome"], UriKind.Absolute, out var home) ||
    (!builder.Environment.IsDevelopment() && home.Scheme != Uri.UriSchemeHttps))
    throw new InvalidOperationException("Set Workspace:UiHome to the public HTTPS overview URL.");
using (var validation = new HttpClient())
    PrivatePdfStorage.Configure(validation, builder.Configuration);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddConcurrencyLimiter("expensive", limits =>
    {
        limits.PermitLimit = 4;
        limits.QueueLimit = 0;
    });
});
builder.Services.AddScoped<UsageBudget>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<NpgsqlDataSource>(
    _ => NpgsqlDataSource.Create(connectionString));

builder.Services.AddHttpClient<GeminiEmbeddingClient>(client =>
{
    client.BaseAddress = new Uri(
        "https://generativelanguage.googleapis.com/v1beta/");
    client.DefaultRequestHeaders.Add("x-goog-api-key", apiKey);
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddScoped<DocumentSearchService>();

builder.Services.AddHttpClient<GeminiAnswerClient>(client =>
{
    client.BaseAddress = new Uri(
        "https://generativelanguage.googleapis.com/v1beta/");

    client.DefaultRequestHeaders.Add("x-goog-api-key", apiKey);
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.AddWorkspaceAuth();
builder.Services.AddScoped<OwnedDocuments>();

builder.Services.AddHttpClient<PrivatePdfStorage>((services, client) =>
       PrivatePdfStorage.Configure(client, services.GetRequiredService<IConfiguration>()))
       .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
       .RedactLoggedHeaders(new[] { "apikey" });

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

if (app.Configuration["Hosting:TrustedProxyIp"] is { Length: > 0 } proxyIp)
{
    var forwarding = new ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1
    };
    forwarding.KnownProxies.Add(System.Net.IPAddress.Parse(proxyIp));
    app.UseForwardedHeaders(forwarding);
}
app.UseRouting();
if (app.Environment.IsProduction())
{
    var publicUi = new Uri(app.Configuration["Workspace:UiHome"]!);

    app.Use(async (context, next) =>
    {
        var path = context.Request.Path;
        if (path == "/api/auth/login" || path == "/signin-google")
        {
            context.Request.Scheme = publicUi.Scheme;
            context.Request.Host = publicUi.IsDefaultPort
                ? new HostString(publicUi.Host)
                : new HostString(publicUi.Host, publicUi.Port);
        }

        await next();
    });
}
app.UseWorkspaceAuth();
app.UseRateLimiter();

app.Use(async (context, next) =>
{
    try { await next(); }
    catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested &&
        (context.Request.Path == "/api/ask" || context.Request.Path == "/api/search") &&
        ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidDataException)
    {
        var invalid = ex is System.Text.Json.JsonException or InvalidDataException;
        app.Logger.LogWarning("AI request failed: {Kind}, upstream {Status}", ex.GetType().Name,
            (ex as HttpRequestException)?.StatusCode);
        await Results.Problem(statusCode: invalid ? 502 : 503,
            title: invalid ? "AI service returned an unusable response." : "AI service is unavailable. Try again later.")
            .ExecuteAsync(context);
    }
});
app.MapControllers();

app.Run();