using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FluentValidation;
using FluentValidation.AspNetCore;
using Mapster;
using MapsterMapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using VFMS.API.Extensions;
using VFMS.API.Realtime;
using Microsoft.AspNetCore.SignalR;
using VFMS.Application.Interfaces;
using VFMS.Application.Mappings;
using VFMS.Application.Services;
using VFMS.Application.Settings;
using VFMS.Contracts.Auth.Validators;
using VFMS.Contracts.Users.Validators;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Identity;
using VFMS.Infrastructure.Repositories;
using VFMS.Infrastructure.Workers;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// ── Database ──────────────────────────────────────────────────
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

builder.Services.AddScoped<RealtimeChangeInterceptor>();
builder.Services.AddDbContext<VfmsDbContext>((sp, options) =>
    options.UseSqlServer(connectionString).AddInterceptors(sp.GetRequiredService<RealtimeChangeInterceptor>()));
builder.Services.AddSignalR();
builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();

// ── FluentValidation ─────────────────────────────────────────
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<LoginRequestValidator>();
builder.Services.AddValidatorsFromAssemblyContaining<WalkInCustomerRequestValidator>();

// ── Application Services (DI) ────────────────────────────────
builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthRepository, AuthRepository>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddPasswordRecovery(builder.Configuration);
builder.Services.AddSingleton(CustomerPasswordSetupSettings.FromConfiguration(
    builder.Configuration["CustomerPasswordSetup:SetupUrl"],
    builder.Environment.IsDevelopment(),
    builder.Configuration.GetValue<int?>("CustomerPasswordSetup:TokenLifetimeHours")));
builder.Services.AddScoped<IUserAdministrationRepository, UserAdministrationRepository>();
builder.Services.AddScoped<IUserAdministrationService, UserAdministrationService>();
builder.Services.AddSystemAdministrationModule();
builder.Services.AddEquipmentModule();
builder.Services.AddSupplementModule();
builder.Services.AddCompetitionModule();
builder.Services.AddDataProtection();
builder.Services.AddTrainerModule();
builder.Services.AddYogaModule();
builder.Services.AddWorkoutModule(builder.Configuration);
builder.Services.AddCheckInModule(builder.Configuration, builder.Environment);
builder.Services.AddMembershipPlanModule();
builder.Services.AddMembershipPurchaseModule(builder.Configuration);
builder.Services.AddPersonalTrainingModule();
builder.Services.AddLockerModule();
builder.Services.AddMembershipFreezePolicyModule();
builder.Services.AddMembershipFreezeRequestModule();
builder.Services.AddMembershipFreezeReviewModule();
builder.Services.AddMembershipFreezeLifecycleModule();
builder.Services.AddPromotionModule();
builder.Services.AddAnnouncementModule();
builder.Services.AddNotificationModule();
builder.Services.AddFeedbackModule();
builder.Services.AddConsultationModule();

var mapsterConfig = new TypeAdapterConfig();
mapsterConfig.Scan(typeof(UserAdministrationMapping).Assembly);
builder.Services.AddSingleton(mapsterConfig);
builder.Services.AddScoped<IMapper, ServiceMapper>();

// ── JWT Authentication ────────────────────────────────────────
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var secret = jwtSettings["Secret"] ?? throw new InvalidOperationException("JwtSettings:Secret is not configured.");

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings["Issuer"],
        ValidAudience = jwtSettings["Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        ClockSkew = TimeSpan.Zero
    };
    options.Events = new JwtBearerEvents
    {
        // Browsers cannot set headers on the SignalR WebSocket, so the hub reads the token from the query string.
        OnMessageReceived = context =>
        {
            var token = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                context.Token = token;
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var userId = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId))
            {
                context.Fail("The access token does not identify a user.");
                return;
            }

            var version = context.Principal?.FindFirst("access_version")?.Value ?? "0";
            if (!int.TryParse(version, out var accessVersion))
            {
                context.Fail("Invalid access version.");
                return;
            }

            var dbContext = context.HttpContext.RequestServices.GetRequiredService<VfmsDbContext>();
            var isActive = await dbContext.ApplicationUsers
                .AsNoTracking()
                .AnyAsync(user =>
                    user.UserId == userId && user.AccountStatus == AccountStatus.Active && user.AccessVersion == accessVersion,
                    context.HttpContext.RequestAborted);

            if (!isActive)
                context.Fail("The account is not active.");
        }
    };
});

builder.Services.AddAuthorization();

// Restrict cross-origin access to configured clients; development uses the WASM launch URLs.
var clientOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? (builder.Environment.IsDevelopment()
        ? ["https://localhost:7246", "http://localhost:5273"]
        : Array.Empty<string>());
builder.Services.AddCors(options => options.AddPolicy("VfmsClient", policy =>
    policy.WithOrigins(clientOrigins).AllowAnyHeader().AllowAnyMethod()));

// ── Controllers ───────────────────────────────────────────────
builder.Services.AddControllers();

// ── Swagger with Bearer Auth ──────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "VFMS API",
        Version = "v1",
        Description = "Victor Fitness & Gym Management System – REST API"
    });

    // Add JWT Bearer security definition
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT token. Example: Bearer {your_token}"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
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

var app = builder.Build();

// ── Seed Database ─────────────────────────────────────────────
await DbInitializer.SeedAsync(app.Services);

// ── Middleware Pipeline ───────────────────────────────────────
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("VfmsClient");

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<RealtimeHub>("/hubs/realtime");

app.Run();
