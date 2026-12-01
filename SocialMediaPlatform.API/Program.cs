using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Amazon.Runtime;
using Amazon.S3;
using DotNetEnv;
using SocialMediaPlatform.Business.Interfaces;
using SocialMediaPlatform.Business.Services;
using SocialMediaPlatform.Data;
using SocialMediaPlatform.Entities.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Text;
using SocialMediaPlatform.Business.Mappings;
using SocialMediaPlatform.Data.Interfaces;
using SocialMediaPlatform.Data.Repositories;
using Microsoft.OpenApi.Models;
using Scalar.AspNetCore;
using StackExchange.Redis;           
using SocialMediaPlatform.API.Realtime;      

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpContextAccessor();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// Load .env
Env.Load();
builder.Configuration.AddEnvironmentVariables();

// HİBRİT GETTER: önce .env (Env.GetString), yoksa gerçek environment
string GetEnv(string k) =>
    Env.GetString(k) ?? Environment.GetEnvironmentVariable(k)
    ?? throw new Exception($"⚠️ {k} not found in .env or environment variables");


// Redis connection (env: REDIS_CONNECTION)
// Örn: Docker'da "redis:6379,abortConnect=false", lokalde "localhost:6379,abortConnect=false"
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var redisConn = GetEnv("REDIS_CONNECTION");
    return ConnectionMultiplexer.Connect(redisConn);
});


/*
// Presence service (Redis üstünden online/lastSeen)
builder.Services.AddSingleton<IPresenceService, PresenceService>();


// SignalR scale-out (çoklu API replika için)
builder.Services.AddSignalR().AddStackExchangeRedis(GetEnv("REDIS_CONNECTION"), opts =>
{
    opts.Configuration.ChannelPrefix = "socialmedia";
});
*/

builder.Services.AddSingleton<IPresenceService, InMemoryPresenceService>(); // In-memory

builder.Services.AddSignalR(o =>
{
    o.EnableDetailedErrors = true;
});


builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo 
    { 
        Title = "SocialMediaPlatform API", 
        Version = "v1" 
    });

    // JWT Bearer’ı Http tipiyle tanımlıyoruz:
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Bearer token. Sadece token kısmını girin.",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,    // ← Burayı ApiKey yerine Http yapıyoruz
        Scheme = "bearer",                 // ← küçük harf “bearer”
        BearerFormat = "JWT",
        Reference = new OpenApiReference
        {
            Type = ReferenceType.SecurityScheme,
            Id = "Bearer"
        }
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            // Burada da tanımladığımız Bearer’ı kullanıyoruz:
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference 
                { 
                    Type = ReferenceType.SecurityScheme, 
                    Id = "Bearer" 
                }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddAutoMapper(typeof(MappingProfile));

// Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<UserManager<AppUser>>();
builder.Services.AddScoped<SignInManager<AppUser>>();
builder.Services.AddScoped<IPostRepository, PostRepository>();
builder.Services.AddScoped<IPostService, PostService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ICommentRepository, CommentRepository>();
builder.Services.AddScoped<ICommentService, CommentService>();
builder.Services.AddScoped<IStoryRepository, StoryRepository>();
builder.Services.AddScoped<IStoryService, StoryService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IFollowRepository, FollowRepository>();
builder.Services.AddScoped<IFollowService, FollowService>();
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IPrivacyService, PrivacyService>();
builder.Services.AddScoped<IMessageRepository, MessageRepository>();
builder.Services.AddScoped<IMessageService, MessageService>();
builder.Services.AddScoped<IMediaRepository, MediaRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// File storage: "local" saves to the uploads folder, "s3" uses an S3-compatible bucket (Cloudflare R2)
var storageProvider = builder.Configuration["STORAGE_PROVIDER"] ?? "local";
if (storageProvider == "s3")
{
    var s3Config = new AmazonS3Config
    {
        ServiceURL = GetEnv("S3_SERVICE_URL"),
        AuthenticationRegion = "auto",
        ForcePathStyle = true,
        // R2 rejects the checksums newer AWS SDKs send by default
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
    };
    builder.Services.AddSingleton<IAmazonS3>(
        new AmazonS3Client(GetEnv("S3_ACCESS_KEY"), GetEnv("S3_SECRET_KEY"), s3Config));

    var bucketName = GetEnv("S3_BUCKET");
    var publicBaseUrl = GetEnv("S3_PUBLIC_URL");
    builder.Services.AddScoped<IFileStorageService>(sp =>
        new S3FileStorageService(sp.GetRequiredService<IAmazonS3>(), bucketName, publicBaseUrl));
}
else
{
    builder.Services.AddScoped<IFileStorageService, FileStorageService>();
}


builder.Services.AddIdentityCore<AppUser>(options => { })
    .AddRoles<AppRole>()
    .AddEntityFrameworkStores<SocialMediaDbContext>()
    .AddDefaultTokenProviders();


var connectionString =
    Environment.GetEnvironmentVariable("DB_CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DB_CONNECTION_STRING not found.");


// DbContext added to services
builder.Services.AddDbContext<SocialMediaDbContext>(options =>
    options.UseNpgsql(connectionString, b => b.MigrationsAssembly("SocialMediaPlatform.Data")));

// JWT Yapılandırması
var jwtKey      = GetEnv("JWT_KEY");
var jwtIssuer   = GetEnv("JWT_ISSUER");
var jwtAudience = GetEnv("JWT_AUDIENCE");
var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = key
        };

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                Console.WriteLine($"Authentication failed: {context.Exception.Message}");
                return Task.CompletedTask;
            },
            OnChallenge = context =>
            {
                Console.WriteLine("OnChallenge triggered: " + context.ErrorDescription);
                return Task.CompletedTask;
            },
            OnMessageReceived = context =>
            {
                var authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
                // 1) Normal Authorization header'dan al
                if (!string.IsNullOrEmpty(authHeader))
                {
                    if (authHeader.StartsWith("Bearer "))
                        context.Token = authHeader.Substring(7);
                    else
                        context.Token = authHeader;
                }
                
                // 2) SignalR için query-string'ten token’a izin ver (WebSocket/SSE)
                if (string.IsNullOrEmpty(context.Token))
                {
                    var accessToken = context.Request.Query["access_token"];
                    var path = context.HttpContext.Request.Path;
                    if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/chat"))
                    {
                        context.Token = accessToken;
                    }
                }
                
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader();
        
        options.AddPolicy("SignalRDev", p =>
            p.WithOrigins("http://localhost:8088")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials());
    });
});

// Behind Azure's ingress every request comes from the proxy; these headers carry the real client IP and the https scheme
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // The proxy's address isn't fixed, so the headers are accepted from any network.
    // ForwardLimit stays 1: only the entry the proxy itself appended is used, so clients can't fake their IP.
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// Rate limiting: strict for login/register (password guessing), generous for everything else.
// Limits come from configuration (RATE_LIMIT_AUTH_PER_MINUTE, RATE_LIMIT_PER_MINUTE) with these defaults.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        return ValueTask.CompletedTask;
    };

    // Per user when logged in, per IP otherwise
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var key = userId != null ? $"user:{userId}" : $"ip:{ClientIp(context)}";
        return RateLimitPartition.GetFixedWindowLimiter(key,
            _ => PerMinute(context, "RATE_LIMIT_PER_MINUTE", 100));
    });

    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientIp(context),
            _ => PerMinute(context, "RATE_LIMIT_AUTH_PER_MINUTE", 5)));
});

static string ClientIp(HttpContext context) =>
    context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

static FixedWindowRateLimiterOptions PerMinute(HttpContext context, string configKey, int defaultLimit) => new()
{
    PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue(configKey, defaultLimit),
    Window = TimeSpan.FromMinutes(1),
    QueueLimit = 0
};

// GET /health: Azure probes this and restarts the app when it fails
builder.Services.AddHealthChecks()
    .AddDbContextCheck<SocialMediaDbContext>();

var app = builder.Build();

// Global exception handling — must be FIRST so it wraps the whole pipeline.
// (Found via E2E: this middleware existed but was never registered, so every
// service exception surfaced as a raw 500 instead of the mapped 400/403/404/409.)
app.UseMiddleware<SocialMediaPlatform.API.Middleware.GlobalExceptionHandlingMiddleware>();

// Before anything that looks at the client IP or the scheme (rate limiting, https redirection)
app.UseForwardedHeaders();

// Create/update the database schema on startup, in every environment. EF Core 9 locks the
// database while migrating, so instances starting at the same time can't collide.
// (E2E tests migrate their own throwaway database instead.)
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SocialMediaDbContext>();
    db.Database.Migrate();
}

app.UseHttpsRedirection();

// Serve uploaded media (FileStorageService saves files here and returns "/uploads/<file>" urls)
if (storageProvider == "local")
{
    var uploadsFolder = app.Configuration["UploadsFolder"] ?? "uploads";
    var uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), uploadsFolder);
    Directory.CreateDirectory(uploadsPath);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadsPath),
        RequestPath = "/" + uploadsFolder
    });
}

// JWT Authentication
app.UseRouting();
app.UseCors("AllowAll");
app.UseAuthentication();
app.UseRateLimiter(); // after authentication, so logged-in users are limited by user id
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").DisableRateLimiting();

// SignalR Chat Hub
app.MapHub<ChatHub>("/hubs/chat")
    .RequireAuthorization()
    .RequireCors("SignalRDev");

// PostgreSQL connection test (skipped under E2E tests: they replace the DbContext
// connection via DI, but this raw check would still use the .env connection string)
if (!app.Environment.IsEnvironment("Testing"))
{
    using var conn = new NpgsqlConnection(connectionString);
    conn.Open();
    using (var cmd = new NpgsqlCommand("SELECT version()", conn))
    {
        var version = cmd.ExecuteScalar()?.ToString();
        Console.WriteLine($"✅ PostgreSQL version: {version}");
    }
}


// Kök isteği / → /scalar/v1 yönlendir
app.MapGet("/", context =>
{
    context.Response.Redirect("/scalar/v1");
    return Task.CompletedTask;
});

if (app.Environment.IsDevelopment())
{
    // OpenAPI JSON’ınızı /openapi/v1.json altına taşıyın
    app.UseSwagger(options =>
    {
        options.RouteTemplate = "openapi/{documentName}.json";
    });
    
    // Scalar UI
    app.MapScalarApiReference(o =>
            o.WithTheme(ScalarTheme.DeepSpace)   // İstediğiniz temayı seçin
    );
}

app.Run();

// Makes the auto-generated Program class visible to WebApplicationFactory<Program>
// in the E2E tests ( its a standard pattern for minimal-hosting apps).
public partial class Program { }
