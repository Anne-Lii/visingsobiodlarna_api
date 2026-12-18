using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using visingsobiodlarna_backend.Models;
using visingsobiodlarna_backend.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using visingsobiodlarna_backend.Services;
using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://*:{port}");

//CORS-tjänst
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowLocalhost", policy =>
    {
        policy.WithOrigins(
            "http://localhost:3000",
            "https://localhost:3000"
            ) //Tillåt begärningar från localhost:3000

              .AllowAnyHeader() //Tillåt alla headers
              .AllowAnyMethod()//Tillåt alla HTTP-metoder (GET, POST, PUT, DELETE, etc.)
              .AllowCredentials();
    });
});

//Krav på lösenord vid registrering
builder.Services.Configure<IdentityOptions>(options =>
{
    options.Password.RequireDigit = true;//krav på minst en siffra
    options.Password.RequireLowercase = false;//inget krav på små bokstäver
    options.Password.RequireUppercase = false;//inget krav på stora bokstäver
    options.Password.RequireNonAlphanumeric = false;//inget krav på specialtecken
    options.Password.RequiredLength = 6;//krav på minst 6 tecken
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        //undviker serialiseringsfel vid objekt som referar till varandra hive - apiary - hive - 
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        
        //Automatisk konvertering till camelCase
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        
        //JSON hanterar stora/små bokstäver i property-namn
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
    });

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "visingsobiodlarna-backend",
        Version = "v1"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Skriv: Bearer {din JWT-token}"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});


builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrEmpty(connectionString))
    {
        throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    }

    options.UseSqlServer(connectionString, sqlOptions =>
    {
        sqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorNumbersToAdd: null
        );
    });
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();
    

    //kontroll av JWTkey
    var jwtKey = builder.Configuration["Jwt:Key"];
    if (string.IsNullOrEmpty(jwtKey))
    {
        throw new InvalidOperationException("JWT Key not found in configuration.");
    }

//Registrerar autentisering och ange JWT som standard
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})

.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"])),
        RoleClaimType = ClaimTypes.Role
    };

    //Ta token från cookies om den inte finns i Authorization-headern
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Cookies.ContainsKey("jwt"))
            {
                context.Token = context.Request.Cookies["jwt"];
            }
            return Task.CompletedTask;
        }
    };
});

//BlobStorage för dokument
builder.Services.Configure<AzureBlobStorageSettings>(
    builder.Configuration.GetSection("BlobStorage"));

//Hämta blob storage connection string från miljövariabeln
var blobConnection = builder.Configuration["BlobStorage:ConnectionString"];
if (string.IsNullOrEmpty(blobConnection))
{
    throw new Exception("Blob storage connection string saknas i miljövariabeln 'BlobStorage__ConnectionString'.");
}

// Spara säkerhetsnycklar i Azure Blob Storage i produktion
if (!builder.Environment.IsDevelopment())
{
    builder.Services.AddDataProtection()
        .SetApplicationName("Visingsobiodlarna")
        .PersistKeysToAzureBlobStorage(
            blobConnection,
            "dataprotection-keys",
            "keys.xml");
}

// Override appsettings så BlobService får rätt string
builder.Services.PostConfigure<AzureBlobStorageSettings>(settings =>
{
    settings.ConnectionString = blobConnection;
});

//Registrerar BlobService för hantering av dokument i Azure Blob Storage
builder.Services.AddScoped<IBlobService, BlobService>();

//Registrerar e-posttjänst beroende på miljö
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddScoped<IEmailService, LocalEmailService>();
}
else
{
    builder.Services.AddHttpClient<IEmailService, EmailService>();
}

//Begränsar antalet försök till lösenordsåterställning
builder.Services.AddRateLimiter(options =>
{
    //Returnerar HTTP 429 om gränsen överskrids
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    //Maximalt 5 återställningsförsök per IP-adress under 10 minuter
    options.AddPolicy("PasswordReset", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

//Bygger applikationen med alla registrerade tjänster och inställningar
var app = builder.Build();

//Lokal funktion för att seeda roller, tar app som parameter
static async Task SeedRolesAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var services = scope.ServiceProvider;
    await RoleInitializer.SeedRolesAsync(services);
}

//Swagger bara i dev
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

//app.UseHttpsRedirection();
app.UseRouting();

//CORS
app.UseCors("AllowLocalhost");

//Aktiverar begränsning av antalet anrop
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

//Serving static React build
app.UseDefaultFiles();
app.UseStaticFiles();

//API routes
app.MapControllers();

//Test endpoint
app.MapGet("/api/test", () => "API fungerar!");

//Seed roles BEFORE fallback, AFTER services
await SeedRolesAsync(app);

//Log incoming requests
app.Use(async (context, next) =>
{
    Console.WriteLine($"Request: {context.Request.Method} {context.Request.Path}");
    await next();
});

//React fallback for client-side routing
app.MapFallbackToFile("index.html");

//Run app
app.Run();