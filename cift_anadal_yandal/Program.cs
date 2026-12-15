using cift_anadal_yandal.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
bool dockerHttpOnly = builder.Configuration.GetValue<bool>("DockerHttpOnly");

var connectionString = builder.Configuration.GetConnectionString("CiftAnadalYandalDbContext")
    ?? throw new InvalidOperationException("Connection string 'CiftAnadalYandalDbContext' not found.");

builder.Services.AddDbContext<CiftAnadalYandalDbContext>(options =>
    options.UseSqlServer(
        connectionString,
        sqlOptions => sqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorNumbersToAdd: null)));

// Azure App Service / Reverse Proxy arkasında gerçek istemci IP'sini okumak için
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Add services to the container.
builder.Services.AddControllersWithViews();

// Kimlik Doğrulama (Authentication) Servislerini Ekliyoruz
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Kullanicilar/Login";
        options.AccessDeniedPath = "/Kullanicilar/AccessDenied";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = dockerHttpOnly
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        options.SlidingExpiration = true;
    });

// IP bazlı giriş hız sınırlaması (1 IP dakikada en fazla 5 deneme)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("LoginLimiti", httpContext =>
    {
        string ipAdresi = httpContext.Connection.RemoteIpAddress?.ToString() ?? "bilinmeyen";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ipAdresi,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 5,
                QueueLimit = 0
            });
    });
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<cift_anadal_yandal.Services.IslemKaydiServisi>();
builder.Services.AddScoped<cift_anadal_yandal.Services.YonergeKontrolServisi>();
builder.Services.AddScoped<cift_anadal_yandal.Services.DosyaGuvenlikServisi>();
builder.Services.AddScoped<cift_anadal_yandal.Services.KararUyariServisi>();

var app = builder.Build();

app.UseForwardedHeaders();

// Clickjacking, MIME sniffing ve CSP koruması
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.Append("Content-Security-Policy",
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:;");
    await next();
});

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    if (!dockerHttpOnly)
    {
        app.UseHsts();
    }
}

if (!dockerHttpOnly)
{
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication(); // Bu kod UseAuthorization'dan ÖNCE gelmek zorundadır
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();