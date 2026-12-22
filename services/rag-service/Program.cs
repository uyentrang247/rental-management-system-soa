using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using RentalManagement.Services.Rag;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient("AccountVerification", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddHttpClient("ContractService", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003");
    client.Timeout = TimeSpan.FromSeconds(5);
});

var localAuth = new ConfigurationBuilder();
if (builder.Environment.IsDevelopment())
    localAuth.AddJsonFile(Path.Combine(builder.Environment.ContentRootPath, "..", "auth-service", "appsettings.json"), optional: true);

var authDefaults = localAuth.Build();
string JwtSetting(string name) => builder.Configuration[$"Jwt:{name}"] ?? authDefaults[$"Jwt:{name}"]
    ?? throw new InvalidOperationException($"Jwt:{name} is missing.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = JwtSetting("Issuer"),
        ValidAudience = JwtSetting("Audience"),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSetting("Key")))
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            if (!long.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) || id <= 0)
                context.Fail("Invalid user identifier.");
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = _ =>
        new BadRequestObjectResult(ApiResponse<object>.Fail("Dữ liệu gửi lên không hợp lệ. Vui lòng kiểm tra lại.", 400));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Rental Management - RAG Knowledge & Chatbot Service API", Version = "v2" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

// Database-per-Service: rag.db (SQLite + FTS5 + Embedding BLOB)
var dbPath = builder.Configuration["Rag:DbPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "rag.db");
builder.Services.AddSingleton(new RagVectorStore(dbPath));
builder.Services.AddSingleton<RagResponseCache>();

// LLM Providers: Gemini API (Cloud 1-2s, Free Tier) + Ollama (Local Offline) via CompositeLlmClient
var ollamaBaseUrl = builder.Configuration["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434";
builder.Services.AddHttpClient<OllamaClient>(client =>
{
    client.BaseAddress = new Uri(ollamaBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("Ollama:TimeoutSeconds", 90));
});
builder.Services.AddHttpClient<GeminiLlmClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gemini:BaseUrl"] ?? "https://generativelanguage.googleapis.com");
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("Gemini:TimeoutSeconds", 25));
});
builder.Services.AddHttpClient<NvidiaLlmClient>(client =>
{
    var baseUrl = builder.Configuration["Nvidia:BaseUrl"] ?? "https://integrate.api.nvidia.com/v1/";
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(builder.Configuration.GetValue("Nvidia:TimeoutSeconds", 25), 1, 120));
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ILlmGenerator, CompositeLlmClient>();
builder.Services.AddHttpClient<IEmbeddingClient, OllamaEmbeddingClient>(client =>
{
    client.BaseAddress = new Uri(ollamaBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("Ollama:EmbeddingTimeoutSeconds", 45));
});

builder.Services.AddScoped<DocumentIngestionService>();
builder.Services.AddScoped<HybridRetriever>();
builder.Services.AddHttpClient("RagHealth", client => client.Timeout = TimeSpan.FromSeconds(3));
builder.Services.AddHttpClient("NvidiaHealth", client => client.Timeout = TimeSpan.FromSeconds(3))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<RagReadinessHealth>();
builder.Services.AddScoped<ITenantScopeResolver, TenantScopeResolver>();

// Keep legacy FaqRetriever singleton for backward compatibility
var faqPath = Path.Combine(AppContext.BaseDirectory, "Knowledge", "huong-dan-cong-khach-thue.md");
if (File.Exists(faqPath))
    builder.Services.AddSingleton(new FaqRetriever(File.ReadAllText(faqPath)));

var app = builder.Build();

// Seed default FAQ + Sample Rental Policy into rag.db on first startup
using (var scope = app.Services.CreateScope())
{
    var ingestion = scope.ServiceProvider.GetRequiredService<DocumentIngestionService>();
    var knowledgeDir = Path.Combine(AppContext.BaseDirectory, "Knowledge");
    await ingestion.SeedDefaultKnowledgeIfEmptyAsync(knowledgeDir,
        includeDemoPolicies: builder.Configuration.GetValue<bool?>("Rag:SeedDemoPolicies") ?? app.Environment.IsDevelopment());
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "RAG Service API v2");
        c.RoutePrefix = "swagger";
    });
}

app.UseAuthentication();
app.UseWhen(context => context.Request.Path != "/api/health" && context.Request.Path != "/api/health/ready",
    pipeline => pipeline.UseMiddleware<RentalManagement.Security.ActiveAccountMiddleware>());
app.UseAuthorization();
app.MapControllers();
// Liveness is independent of optional/remote dependencies. Readiness reports actual capability.
app.MapGet("/api/health", () => new { service = "rag-service", status = "Alive", readiness = "/api/health/ready" });
app.MapGet("/api/health/ready", async (RagReadinessHealth health, CancellationToken token) =>
{
    var report = await health.CheckAsync(token);
    return Results.Json(report, statusCode: report.Ready ? 200 : 503);
});
app.Run();

public partial class Program;
