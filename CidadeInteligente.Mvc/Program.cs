using CidadeInteligente.Mvc.Filters;
using CidadeInteligente.Mvc.Middleware;
using Prometheus;
using Serilog;
using CidadeInteligente.Application;
using CidadeInteligente.Infrastructure;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace CidadeInteligente.Mvc;

public class Program
{
    public static async Task Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        ConfigureLogging(builder);
        ConfigureServices(builder);

        WebApplication app = builder.Build();

        try
        {
            ConfigurePipeline(app);

            await app.RunAsync();
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    private static void ConfigureLogging(WebApplicationBuilder builder)
        => builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

    private static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.Services
            .AddInfrastructure(builder.Configuration)
            .AddApplication();

        ConfigureCookiesAuthentication(builder);
        ConfigureRateLimiting(builder.Services);

        IMvcBuilder mvcBuilder = builder.Services
            .AddControllersWithViews(options => options.Filters.Add<NotificationResultFilter>())
            .ConfigureApiBehaviorOptions(options => options.SuppressModelStateInvalidFilter = true);

#if DEBUG
        mvcBuilder.AddRazorRuntimeCompilation();
#endif

        builder.Services.AddAuthorization();
        builder.Services.AddHealthChecks();
    }

    private static void ConfigureCookiesAuthentication(WebApplicationBuilder builder)
    {
        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/login";
                options.LogoutPath = "/logout";
                options.AccessDeniedPath = "/forbidden";
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });
    }

    private static void ConfigureRateLimiting(IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    private static void ConfigurePipeline(WebApplication app)
    {
        app.UseHttpsRedirection();

        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<ExceptionMiddleware>();
        app.UseSerilogRequestLogging();

        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapStaticAssets();

        app.MapControllers();
        app.MapMetrics();
        app.MapHealthChecks("/health");

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Projects}/{action=Index}/{id?}")
            .WithStaticAssets();
    }
}
