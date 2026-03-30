using System.Text;
using EarlyPayAPI.Data;
using EarlyPayAPI.Services;
using EarlyPayAPI.Workers;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);


// ── Database ───────────────────────────────────────────────────────────────────
// Npgsql maps .NET DateTime to Postgres timestamptz. UseNodaTime is an optional
// upgrade path, but plain UTC DateTimes work fine for this project.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// ── JWT Authentication ─────────────────────────────────────────────────────────
// We use symmetric signing: the same key signs and verifies tokens.
// In production you'd use asymmetric keys (RS256) so verification services
// don't need the private signing key.
var jwtKey = builder.Configuration["Jwt:Key"]!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // .NET 8+ uses JsonWebTokenHandler by default, which maps "sub" to the long
        // ClaimTypes.NameIdentifier URI. Setting MapInboundClaims = false preserves
        // the original claim names so we can read User.FindFirstValue("sub") directly.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer           = true,
            ValidateAudience         = true,
            ValidateLifetime         = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer              = builder.Configuration["Jwt:Issuer"],
            ValidAudience            = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew                = TimeSpan.Zero // no grace period — tokens expire exactly on time
        };
    });

builder.Services.AddAuthorization();

// ── Hangfire ───────────────────────────────────────────────────────────────────
// Hangfire stores its job queue in Postgres, same DB as our application.
// This avoids a second message broker and keeps the local dev setup simple.
// In production at Monzo-scale you'd use a dedicated queue (Kafka/SQS), but for
// a portfolio project the tradeoff is deliberate and worth explaining.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")!;
builder.Services.AddHangfire(config =>
    config.UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connectionString)));
builder.Services.AddHangfireServer();

// ── Swagger ────────────────────────────────────────────────────────────────────
// We configure Swagger to understand JWT Bearer tokens so you can authorise
// directly from the Swagger UI — useful for live demos.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title       = "EarlyPayAPI",
        Version     = "v1",
        Description = "Salary detection and early wage access API — simulating Monzo's get-paid-early feature."
    });

    // Adds the [Authorize] padlock to protected endpoints in the Swagger UI
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name         = "Authorization",
        Type         = SecuritySchemeType.Http,
        Scheme       = "Bearer",
        BearerFormat = "JWT",
        In           = ParameterLocation.Header,
        Description  = "Enter your JWT token. Example: eyJhbGci..."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            []
        }
    });
});

builder.Services.AddControllers();

// ── Application services ───────────────────────────────────────────────────────
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<ITransactionService, TransactionService>();
builder.Services.AddScoped<ISalaryDetectionService, SalaryDetectionService>();
builder.Services.AddScoped<IEarlyAccessService, EarlyAccessService>();
builder.Services.AddScoped<IWebhookDeliveryService, WebhookDeliveryService>();
builder.Services.AddScoped<SettlementWorker>();

// HttpClient for webhook delivery — named client with a 10s timeout
builder.Services.AddHttpClient("Webhooks", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});

var app = builder.Build();

// ── Middleware pipeline ────────────────────────────────────────────────────────
// ── Static files (demo UI) ─────────────────────────────────────────────────────
// wwwroot/index.html is served at "/" — gives interviewers a visual demo without
// needing to construct curl commands or navigate Swagger manually.
app.UseDefaultFiles();
app.UseStaticFiles();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "EarlyPayAPI v1");
        options.RoutePrefix = "api-docs"; // Swagger UI at /api-docs
    });

    // Auto-apply pending migrations on startup in development only.
    // In production, migrations run as a separate deployment step.
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
}

app.UseHttpsRedirection();
app.UseAuthentication(); // must come before UseAuthorization
app.UseAuthorization();

// ── Hangfire recurring job ─────────────────────────────────────────────────────
// Use IRecurringJobManager (service-based API) — the static RecurringJob API
// requires storage to be initialised first, which only happens after app.Run().
var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
recurringJobs.AddOrUpdate<SettlementWorker>(
    recurringJobId: "settlement-worker",
    methodCall:     w => w.RunAsync(),
    cronExpression: Cron.Hourly());

// Hangfire dashboard — in production you'd protect this behind an admin policy
app.UseHangfireDashboard("/hangfire");

app.MapControllers();

app.Run();
