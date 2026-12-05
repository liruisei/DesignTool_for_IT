using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using WinDesign.Api.Common;
using WinDesign.Api.Services;
using WinDesign.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// 以 Windows 服务方式运行时接管生命周期与内容根目录；控制台运行时为空操作。
// 服务在 Production 环境启动，读取 exe 同目录下的 appsettings.Production.json。
builder.Host.UseWindowsService();

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});

builder.Services.AddDbContext<WinDesignDbContext>((sp, options) =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var configuredProvider = configuration["Database:Provider"] ?? "Sqlite";
    if (configuredProvider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
    {
        var connection = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException("缺少 ConnectionStrings:Postgres 配置");
        }
        options.UseNpgsql(connection);
    }
    else
    {
        options.UseSqlite(configuration.GetConnectionString("Sqlite") ?? "Data Source=windesign.db");
    }
});

var jwtSection = builder.Configuration.GetSection("Jwt");
builder.Services.Configure<JwtOptions>(jwtSection);
var jwtOptions = jwtSection.Get<JwtOptions>()
    ?? throw new InvalidOperationException("缺少 Jwt 配置");
if (string.IsNullOrWhiteSpace(jwtOptions.Key) || Encoding.UTF8.GetByteCount(jwtOptions.Key) < 32)
{
    throw new InvalidOperationException("Jwt:Key 至少需要 32 字节");
}

builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddAuthorization(options =>
{
    // 客户端类型隔离：管理客户端令牌只能调用管理接口，设计客户端令牌只能调用设计接口。
    options.AddPolicy(AuthorizationPolicies.AdminClient, policy =>
        policy.RequireClaim("client", "admin"));
    options.AddPolicy(AuthorizationPolicies.DesignClient, policy =>
        policy.RequireClaim("client", "design"));
    options.AddPolicy(AuthorizationPolicies.ClientAccess, policy =>
        policy.RequireAssertion(context =>
            context.User.FindFirst("client")?.Value is "admin" or "design"));
});

var app = builder.Build();
var provider = app.Configuration["Database:Provider"] ?? "Sqlite";

app.UseMiddleware<ErrorHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    time = DateTime.UtcNow,
    provider
}));

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<WinDesignDbContext>();
    await db.Database.EnsureCreatedAsync();
    await DatabaseSchemaUpgrader.EnsureAsync(db);
    await DatabaseSeeder.SeedAsync(db);
    await DatabaseSeeder.EnsurePermissionCatalogAsync(db);
    await DatabaseSeeder.EnsureEquipmentTypeCatalogAsync(db);
    await DatabaseSeeder.EnsureSwitchModelsAsync(db);
    await DatabaseSeeder.EnsureSpecTemplateCatalogAsync(db);
    await DatabaseSeeder.EnsureOptionDictionariesAsync(db);
    app.Logger.LogInformation("数据库已就绪：{Provider}", provider);
}

app.Run();

public partial class Program
{
}
