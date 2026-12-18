namespace visingsobiodlarna_backend.Services;

public class LocalEmailService : IEmailService
{
    public Task SendEmailAsync(
        string to,
        string subject,
        string message)
    {
        //Visar e-postmeddelandet i terminalen vid lokal utveckling
        Console.WriteLine("--------------------------------");
        Console.WriteLine("LOKALT TESTMEJL");
        Console.WriteLine($"Till: {to}");
        Console.WriteLine($"Ämne: {subject}");
        Console.WriteLine($"Meddelande: {message}");
        Console.WriteLine("--------------------------------");

        return Task.CompletedTask;
    }
}