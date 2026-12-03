using DocuSense.Api.Auth;
using DocuSense.Api.Services;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Neon")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Neon.");

var apiKey = builder.Configuration["Gemini:ApiKey"]
    ?? throw new InvalidOperationException("Set Gemini:ApiKey.");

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

app.UseRouting();
app.UseWorkspaceAuth();

app.MapControllers();

app.Run();