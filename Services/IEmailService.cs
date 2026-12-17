namespace visingsobiodlarna_backend.Services;

public interface IEmailService
{
    Task SendEmailAsync(
        string to,
        string subject,
        string message);
}