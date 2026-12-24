using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

[Authorize]
public partial class HomeController(Store db, Gateway gateway, IConfiguration settings, IWebHostEnvironment env) : Controller
{
    [AllowAnonymous, HttpGet]
    public IActionResult Login() => View();

    [AllowAnonymous, HttpPost, EnableRateLimiting("access")]
    public async Task<IActionResult> Login(string role, string password)
    {
        if (role is not ("Operador" or "Supervisor") ||
            password != (settings["Access:"+role] ?? (env.IsDevelopment() ? "demo-"+role : null))
            || string.IsNullOrEmpty(password)) {
            ViewBag.Error="Revisa el perfil y la contraseña.";
            return View();
        }
        var identity = new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.Name,role), new Claim(ClaimTypes.Role,role)
        }, "Session");
        await HttpContext.SignInAsync("Session",new ClaimsPrincipal(identity));
        return Redirect("/");
    }

    [HttpPost]
    public async Task<IActionResult> Logout() {
        await HttpContext.SignOutAsync("Session");
        return Redirect("/");
    }

    IActionResult Flash(string message) {
        TempData["Notice"]=message;
        return Redirect("/");
    }

    async Task<IActionResult> Commit(string action) {
        db.Events.Add(new Audit { Actor=User.Identity!.Name!, Action=action });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Flash("Otro usuario cambió el registro. Actualiza y revisa."); }
        return Flash(action);
    }

    [HttpGet]
    public async Task<IActionResult> History() =>
        View(await db.Events.AsNoTracking().OrderByDescending(e=>e.Id).Take(200).ToListAsync());
}

public class Audit {
    public int Id {get;set;}
    public DateTime Utc {get;set;} = DateTime.UtcNow;
    public required string Actor {get;set;}
    public required string Action {get;set;}
}
