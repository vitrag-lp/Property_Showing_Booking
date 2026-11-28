using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using PropertyShowingBooking.Api.Endpoints;
using PropertyShowingBooking.Api.HealthChecks;
using PropertyShowingBooking.Api.Middleware;
using PropertyShowingBooking.Api.Security;
using PropertyShowingBooking.Application;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Application.Common;
using PropertyShowingBooking.Infrastructure;
using PropertyShowingBooking.Infrastructure.Persistence;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromSeconds(30);
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 1024 * 1024;
    options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
    options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection(SecurityOptions.SectionName));

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddResponseCompression(options => options.EnableForHttps = false);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // The container is expected to sit behind a trusted reverse proxy / load
    // balancer. Restrict KnownProxies/KnownNetworks in a real deployment.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var authEnabled = builder.Configuration.GetValue<bool>("Security:AuthEnabled");
if (authEnabled)
{
    var signingKey = builder.Configuration["Jwt:SigningKey"];
    var authority = builder.Configuration["Jwt:Authority"];
    var issuer = builder.Configuration["Jwt:Issuer"];
    var audience = builder.Configuration["Jwt:Audience"];

    if (string.IsNullOrWhiteSpace(signingKey) && string.IsNullOrWhiteSpace(authority))
    {
        throw new InvalidOperationException(
            "Security:AuthEnabled is true but neither Jwt:SigningKey nor Jwt:Authority is configured.");
    }

    if (!string.IsNullOrWhiteSpace(signingKey) && Encoding.UTF8.GetByteCount(signingKey) < 32)
    {
        throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes for HS256.");
    }

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = builder.Configuration.GetValue("Jwt:RequireHttpsMetadata", true);

            if (!string.IsNullOrWhiteSpace(signingKey))
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = !string.IsNullOrWhiteSpace(issuer),
                    ValidIssuer = issuer,
                    ValidateAudience = !string.IsNullOrWhiteSpace(audience),
                    ValidAudience = audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            }
            else
            {
                options.Authority = authority;
                options.Audience = audience;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            }
        });
}
else
{
    // No default scheme: authentication is a no-op, but the middleware and
    // authorization services are still available for a uniform pipeline.
    builder.Services.AddAuthentication();
}

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Owner", policy => policy.RequireRole("owner"));
    options.AddPolicy("Renter", policy => policy.RequireRole("renter"));
    options.AddPolicy("RenterOrOwner", policy => policy.RequireRole("renter", "owner"));
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
var corsEnabled = allowedOrigins.Length > 0;
if (corsEnabled)
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("Default", policy => policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod());
    });
}

var rateLimitingEnabled = builder.Configuration.GetValue<bool>("RateLimiting:Enabled");
if (rateLimitingEnabled)
{
    var globalPermitLimit = builder.Configuration.GetValue("RateLimiting:Global:PermitLimit", 20_000);
    var globalWindowSeconds = builder.Configuration.GetValue("RateLimiting:Global:WindowSeconds", 1);
    var readsPermitLimit = builder.Configuration.GetValue("RateLimiting:Reads:PermitLimit", 10_000);
    var readsWindowSeconds = builder.Configuration.GetValue("RateLimiting:Reads:WindowSeconds", 1);
    var bookingsPermitLimit = builder.Configuration.GetValue("RateLimiting:Bookings:PermitLimit", 2_000);
    var bookingsWindowSeconds = builder.Configuration.GetValue("RateLimiting:Bookings:WindowSeconds", 10);

    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                ResolvePartitionKey(httpContext),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = globalPermitLimit,
                    Window = TimeSpan.FromSeconds(globalWindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.AddPolicy("reads", httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                ResolvePartitionKey(httpContext),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = readsPermitLimit,
                    Window = TimeSpan.FromSeconds(readsWindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.AddPolicy("bookings", httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                ResolvePartitionKey(httpContext),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = bookingsPermitLimit,
                    Window = TimeSpan.FromSeconds(bookingsWindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

        options.OnRejected = async (context, cancellationToken) =>
        {
            if (context.HttpContext.Response.HasStarted)
            {
                return;
            }

            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = "The rate limit for this endpoint was exceeded. Retry later.",
                Type = "https://httpstatuses.com/429",
                Instance = context.HttpContext.Request.Path
            };
            problem.Extensions["code"] = "rate_limit_exceeded";

            await context.HttpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        };
    });
}

builder.Services.AddRequestTimeouts(options =>
{
    options.DefaultPolicy = new RequestTimeoutPolicy
    {
        Timeout = TimeSpan.FromSeconds(30),
        TimeoutStatusCode = StatusCodes.Status504GatewayTimeout
    };
    options.AddPolicy("booking", new RequestTimeoutPolicy
    {
        Timeout = TimeSpan.FromSeconds(10),
        TimeoutStatusCode = StatusCodes.Status504GatewayTimeout
    });
});

var redisEnabled = builder.Configuration.GetValue<bool>("Redis:Enabled");
var healthChecks = builder.Services
    .AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);

if (redisEnabled)
{
    healthChecks.AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
        diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
        diagnosticContext.Set("TraceId", httpContext.TraceIdentifier);

        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            diagnosticContext.Set("UserId", httpContext.User.FindFirst("sub")?.Value);
        }
    };
});

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseResponseCompression();

if (app.Configuration.GetValue<bool>("Api:UseHttpsRedirection"))
{
    app.UseHttpsRedirection();
    app.UseHsts();
}

if (corsEnabled)
{
    app.UseCors("Default");
}

if (rateLimitingEnabled)
{
    app.UseRateLimiter();
}

app.UseRequestTimeouts();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("live")
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready"),
    ResponseWriter = WriteHealthResponseAsync
}).AllowAnonymous();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = WriteHealthResponseAsync
}).AllowAnonymous();

var swaggerEnabled = app.Configuration.GetValue<bool?>("Swagger:Enabled")
                     ?? app.Environment.IsDevelopment();

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Property Showing Booking API v1");
        options.RoutePrefix = "swagger";
    });
}

app.MapGet("/", (IConfiguration configuration) =>
{
    var docs = swaggerEnabled ? "/swagger" : null;
    return Results.Ok(new
    {
        name = "Property Showing Booking API",
        version = "v1",
        documentation = docs,
        health = new { live = "/health/live", ready = "/health/ready" }
    });
}).AllowAnonymous();

var endpointOptions = new ApiEndpointOptions(authEnabled, rateLimitingEnabled);
var apiV1 = app.MapGroup("/api/v1");
apiV1.MapSlotEndpoints(endpointOptions);
apiV1.MapBookingEndpoints(endpointOptions);

await ApplyMigrationsAsync(app);

app.Run();

static string ResolvePartitionKey(HttpContext httpContext)
{
    if (httpContext.User.Identity?.IsAuthenticated == true)
    {
        return $"user:{httpContext.User.Identity.Name ?? httpContext.User.FindFirst("sub")?.Value ?? "unknown"}";
    }

    return $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
}

static async Task WriteHealthResponseAsync(HttpContext context, HealthReport report)
{
    context.Response.ContentType = "application/json";

    await context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString(),
        checks = report.Entries.Select(entry => new
        {
            name = entry.Key,
            status = entry.Value.Status.ToString(),
            description = entry.Value.Description,
            durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2)
        })
    });
}

static async Task ApplyMigrationsAsync(WebApplication app)
{
    if (!app.Configuration.GetValue<bool>("Database:AutoMigrate"))
    {
        return;
    }

    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    const int maxAttempts = 10;
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            await dbContext.Database.MigrateAsync();
            logger.LogInformation("Database migrations applied successfully.");
            return;
        }
        catch (Exception exception) when (attempt < maxAttempts)
        {
            logger.LogWarning(
                exception,
                "Database migration attempt {Attempt}/{MaxAttempts} failed; retrying in 2 seconds.",
                attempt,
                maxAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    await dbContext.Database.MigrateAsync();
}

public partial class Program;
