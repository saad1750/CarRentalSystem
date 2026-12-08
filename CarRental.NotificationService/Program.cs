using CarRental.NotificationService.Consumers;
using CarRental.NotificationService.Jobs;
using CarRental.NotificationService.Messaging;
using CarRental.NotificationService.Services;

// To måder at køre servicen på:
//   dotnet CarRental.NotificationService.dll          -> kørende consumer (docker compose)
//   dotnet CarRental.NotificationService.dll --job    -> KEDA ScaledJob: tøm køen og afslut
var runAsJob = args.Contains("--job");

if (runAsJob)
{
    // Læs appsettings.json fra programmets egen mappe (bin/...), uanset hvor det startes fra.
    var jobBuilder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory
    });
    AddNotificationCore(jobBuilder.Services, jobBuilder.Configuration);
    jobBuilder.Services.Configure<NotificationJobOptions>(jobBuilder.Configuration.GetSection(NotificationJobOptions.SectionName));
    jobBuilder.Services.AddSingleton<NotificationJob>();

    using var host = jobBuilder.Build();
    await host.Services.GetRequiredService<NotificationJob>().RunAsync();

    // Exit code 0 = jobbet lykkedes (Kubernetes markerer det "Completed").
    // Ugyldige beskeder ligger i dead-letter-køen og får ikke jobbet til at fejle.
    // Kan RabbitMQ ikke nås, kaster RunAsync -> exit code != 0 -> Kubernetes prøver igen (backoffLimit).
    return 0;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

AddNotificationCore(builder.Services, builder.Configuration);

// RabbitMQ: modtager "booking.confirmed" fra Booking Service.
builder.Services.AddHostedService<BookingConfirmedConsumer>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();
app.Run();
return 0;

// Fælles registreringer for begge måder at køre på.
static void AddNotificationCore(IServiceCollection services, IConfiguration configuration)
{
    // Ingen database registreret — krav siger ingen egen database.
    services.AddSingleton<INotificationService, NotificationService>();

    // Kvittering: rigtig email over SMTP. Kundens mail og bilens navn kommer med i eventet (Shared 2.1.0);
    // mangler de (fx et ældre event), slås de op i User Service og Car Service.
    services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
    services.Configure<ServiceUrlOptions>(configuration.GetSection(ServiceUrlOptions.SectionName));
    services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
    services.AddHttpClient(BookingInfoClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
    services.AddSingleton<IBookingInfoClient, BookingInfoClient>();
    // Kun e-mail: kunderne har ikke et telefonnummer i systemet. En SMS-kanal kan tilføjes
    // som en ny INotificationSender uden at ændre resten.
    services.AddSingleton<INotificationSender, EmailNotificationSender>();
    services.AddSingleton<BookingConfirmedHandler>();

    services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
}