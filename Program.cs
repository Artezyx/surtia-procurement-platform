using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var demo = builder.Environment.IsDevelopment();
var sql = config.GetConnectionString("Main");
if (!demo && (string.IsNullOrWhiteSpace(sql) ||
    new[]{"Operador","Supervisor"}.Any(role => config["Access:"+role]?.Length is null or < 14)
    || config["Access:Operador"] == config["Access:Supervisor"]))
    throw new InvalidOperationException("Configura SQL Server y dos contraseñas distintas de 14 caracteres o más.");
builder.Services.AddDbContext<Store>(o => {
    if (string.IsNullOrWhiteSpace(sql)) o.UseSqlite("Data Source=Surtia.db");
    else o.UseSqlServer(sql);
});
builder.Services.AddAntiforgery(o => o.Cookie.Name="Surtia.Csrf");
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAuthentication("Session").AddCookie("Session", o => {
    o.LoginPath = "/Home/Login";
    o.Cookie.Name = "Surtia.Session";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    if (!demo) o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = 429;
    o.AddPolicy("access", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit=12, Window=TimeSpan.FromMinutes(1) }));
});
builder.Services.AddHttpClient("external", h => h.Timeout=TimeSpan.FromSeconds(18))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect=false });
builder.Services.AddScoped<Gateway>();
var app = builder.Build();
using (var scope = app.Services.CreateScope()) {
    var db = scope.ServiceProvider.GetRequiredService<Store>();
    await db.Database.EnsureCreatedAsync();
    await db.Seed();
}
if (!demo) {
    app.UseExceptionHandler(a => a.Run(async c => {
        c.Response.StatusCode = 500;
        await c.Response.WriteAsync("Error interno. Consulta el registro del servidor.");
    }));
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context,next) => {
    context.Response.Headers["Content-Security-Policy"]="default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers.CacheControl="no-store";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", async (Store db) => await db.Database.CanConnectAsync()
    ? Results.Ok(new {status="ok"}) : Results.StatusCode(503));
app.MapControllerRoute("default","{controller=Home}/{action=Index}/{id?}");
app.Run();
