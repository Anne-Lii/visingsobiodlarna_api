using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace visingsobiodlarna_backend.Services;

public class EmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _config;

    //Konstruktor med dependency injection
    public EmailService(HttpClient httpClient, IConfiguration config)
    {
        _httpClient = httpClient;
        _config = config;
    }

    public async Task SendEmailAsync(
        string to,
        string subject,
        string message)
    {
        //Hämtar inställningar från konfigurationen
        var apiKey = _config["Resend:ApiKey"];
        var fromEmail = _config["Resend:FromEmail"];

        //Kontrollerar att inställningarna finns
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Resend API-nyckel saknas.");
        }

        if (string.IsNullOrWhiteSpace(fromEmail))
        {
            throw new InvalidOperationException("Avsändaradress saknas.");
        }

        //Skapar innehållet i e-postmeddelandet
        var email = new
        {
            from = fromEmail,
            to = new[] { to },
            subject = subject,
            text = message
        };

        //Skapar en POST-request till Resends API
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.resend.com/emails");

        //Autentisering med API-nyckel
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);

        //Konverterar innehållet till JSON
        request.Content = JsonContent.Create(email);

        //Skickar begäran till Resend
        using var response = await _httpClient.SendAsync(request);

        //Kontrollerar att begäran lyckades
        response.EnsureSuccessStatusCode();
    }
}