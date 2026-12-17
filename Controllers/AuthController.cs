using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using visingsobiodlarna_backend.Models;
using visingsobiodlarna_backend.DTOs;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.ComponentModel.DataAnnotations;
using visingsobiodlarna_backend.Services;

namespace visingsobiodlarna_backend.Controllers;


[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    //Dependency injection av UserManager, IConfiguration, IWebHostEnvironment och IEmailService
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly IEmailService _emailService;


    //konstruktor med dependency injection
    public AuthController(UserManager<ApplicationUser> userManager, IConfiguration config, IWebHostEnvironment env, IEmailService emailService)
    {
        _userManager = userManager;
        _config = config;
        _env = env;
        _emailService = emailService;
    }

    //Registrerar en ny användare
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterDto model)
    {

        //validering 
        if (string.IsNullOrWhiteSpace(model.Email))
        {
            return BadRequest("E-postadress är obligatorisk.");
        }

        if (!new EmailAddressAttribute().IsValid(model.Email))
        {
            return BadRequest("Ogiltig e-postadress.");
        }

        if (string.IsNullOrWhiteSpace(model.Password))
        {
            return BadRequest("Lösenord är obligatoriskt.");
        }

        if (string.IsNullOrWhiteSpace(model.FirstName) || string.IsNullOrWhiteSpace(model.LastName))
        {
            return BadRequest("Förnamn och efternamn är obligatoriska.");
        }

        //skapar användaren
        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email.ToLower(),
            FirstName = model.FirstName.ToLower(),
            LastName = model.LastName,
            IsApprovedByAdmin = false// Alla nya användarkonton måste godkännas av admin
        };

        var result = await _userManager.CreateAsync(user, model.Password);


        if (result.Succeeded)
        {
            await _userManager.AddToRoleAsync(user, "member");
            return Ok("Användaren registrerad. Väntar på godkännande. (kan ta upp till 24 timmar)");
        }

        return BadRequest(result.Errors);
    }

    //Loggar in användaren och returnerar JWT-token
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginDto model)
    {
        var user = await _userManager.FindByEmailAsync(model.Email);

        if (user == null || !await _userManager.CheckPasswordAsync(user, model.Password))
        {
            return Unauthorized("Fel e-postadress eller lösenord.");
        }

        if (!user.IsApprovedByAdmin)
        {
            return Unauthorized("Kontot är ännu inte godkänt av administratör.");
        }

        var userRoles = await _userManager.GetRolesAsync(user);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.Name, user.FullName ?? ""),
            new Claim(ClaimTypes.Email, user.Email ?? ""),
            new Claim(ClaimTypes.NameIdentifier, user.Id)
        };

        claims.AddRange(userRoles.Select(role => new Claim(ClaimTypes.Role, role)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(12),
            signingCredentials: creds
        );

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

        var isDev = _env.IsDevelopment();
        var cookieOptions = new CookieOptions
        {
            HttpOnly = true,
            Secure = !isDev,                                  
            SameSite = isDev ? SameSiteMode.Lax : SameSiteMode.None,                 
            Expires = DateTime.UtcNow.AddHours(12),
            Path = "/",
            IsEssential = true
        
        };
        /*
        //Domain bara i produktion
        if (!isDev)
        {
            cookieOptions.Domain = "visingsobiodlarna-api.azurewebsites.net";
        }
        */

        Response.Cookies.Append("jwt", tokenString, cookieOptions);

        return Ok(new { message = "Inloggning lyckades", token = tokenString });
    }

    //Loggar ut användaren genom att ta bort JWT-token från cookies
    [HttpPost("logout")]
    public IActionResult Logout()
    {
        var isDev = _env.IsDevelopment();

        var options = new CookieOptions
        {
            Path = "/",
            Secure = !isDev,
            SameSite = isDev ? SameSiteMode.Lax : SameSiteMode.None
        };

        /*
        if (!isDev)
        {
            options.Domain = "visingsobiodlarna-api.azurewebsites.net";
        }
        */

        Response.Cookies.Delete("jwt", options);

        /*
        //Extra security: if there is a host-only cookie 
        if (!isDev)
        {
            Response.Cookies.Delete("jwt", new CookieOptions
            {
                Path = "/",
                Secure = true,
                SameSite = SameSiteMode.None
            });
        }
        */

        return Ok(new { message = "Utloggad" });
    }

    //Validerar JWT-token och returnerar användarens e-postadress och roll
    [HttpGet("validate")]
    public async Task<IActionResult> Validate()
    {
        if (User.Identity?.IsAuthenticated ?? false)
        {
            var email = User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(email))
                return Unauthorized();

            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
                return Unauthorized();

            var roles = await _userManager.GetRolesAsync(user);

            return Ok(new
            {
                email = user.Email,
                role = roles.FirstOrDefault() //Skickar rollen till frontend admin|member
            });
        }

        return Unauthorized();
    }

    //Glömt lösenord
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
    {
        var user = await _userManager.FindByEmailAsync(dto.Email);
        if (user == null) return Ok("Om kontot existerar skickas ett mejl med återställningslänk.");

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
       
        var frontendBaseUrl = _config["Frontend:BaseUrl"];

        var resetUrl = $"{frontendBaseUrl}/reset-password?email={Uri.EscapeDataString(user.Email)}&token={Uri.EscapeDataString(token)}";

        //Skicka mejl med återställningslänk
        await _emailService.SendEmailAsync(
            user.Email!,
            "Återställ ditt lösenord – Visingsöbiodlarna",
            $"Du har begärt att återställa ditt lösenord.\n\n" +
            $"Klicka på följande länk för att välja ett nytt lösenord:\n\n" +
            $"{resetUrl}\n\n" +
            $"Om du inte har begärt ett nytt lösenord kan du ignorera detta mejl.\n\n" +
            $"Med vänliga hälsningar\n" +
            $"Visingsö Biodlarförening"
        );

        return Ok("Om kontot existerar skickas ett mejl med återställningslänk.");
    }

    //Reset lösenord
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
    {
        var user = await _userManager.FindByEmailAsync(dto.Email);
        if (user == null) return BadRequest("Felaktig begäran.");

        var result = await _userManager.ResetPasswordAsync(user, dto.Token, dto.NewPassword);

        if (!result.Succeeded)
            return BadRequest(result.Errors);

        return Ok("Lösenordet har återställts.");
    }


}