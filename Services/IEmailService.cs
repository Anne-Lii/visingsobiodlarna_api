namespace visingsobiodlarna_backend.Services;

public interface IEmailService
{
    Task SendEmailAsync(
        string to, //mottagarens e-postadress
        string subject, //ämnet för e-postmeddelandet
        string message); //innehållet i e-postmeddelandet
}