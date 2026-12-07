using CarRental.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddHttpContextAccessor();

// Frontend taler KUN med API Gateway (Services:Gateway), aldrig direkte med en service.
var gatewayUrl = new Uri(builder.Configuration["Services:Gateway"]!.TrimEnd('/') + "/");

builder.Services.AddHttpClient<AuthApiClient>(client => client.BaseAddress = gatewayUrl);

// Skabelon til jeres egne klienter – sender automatisk brugerens JWT med:
//   builder.Services.AddHttpClient<CarApiClient>(c => c.BaseAddress = gatewayUrl)
//       .AddHttpMessageHandler<BearerTokenHandler>();
builder.Services.AddTransient<BearerTokenHandler>();

// Payment Service (REST via gatewayen). BearerTokenHandler sender brugerens JWT med.
builder.Services.AddHttpClient<PaymentApiClient>(client => client.BaseAddress = gatewayUrl)
    .AddHttpMessageHandler<BearerTokenHandler>();

// Car Service (GraphQL via gatewayen): søgning og AI-anbefalinger. Kræver ikke login.
builder.Services.AddHttpClient<CarGraphQLClient>(client => client.BaseAddress = gatewayUrl);

// Booking Service (REST via gatewayen): opret, annullér, historik og personalets handlinger. Sender brugerens JWT.
builder.Services.AddHttpClient<BookingApiClient>(client => client.BaseAddress = gatewayUrl)
    .AddHttpMessageHandler<BearerTokenHandler>();

// Car Service (REST + GraphQL): én bil og admin-flådestyring. User Service (REST): profil og kundeliste.
builder.Services.AddHttpClient<CarApiClient>(client => client.BaseAddress = gatewayUrl)
    .AddHttpMessageHandler<BearerTokenHandler>();
builder.Services.AddHttpClient<UserApiClient>(client => client.BaseAddress = gatewayUrl)
    .AddHttpMessageHandler<BearerTokenHandler>();

// ---------- Authentication ----------
// Frontend logger brugeren ind med en cookie. Cookien indeholder JWT'en fra User Service,
// så den kan sendes videre til gatewayen (se BearerTokenHandler).
var authBuilder = builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.Name = "carrental.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
    });

// Krav: Google-login via OAuth/OpenID Connect. Slås kun til, hvis ClientId er sat
// (Authentication:Google:ClientId / -ClientSecret – brug user-secrets eller .env, aldrig git).
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
if (!string.IsNullOrWhiteSpace(googleClientId))
{
    authBuilder.AddOpenIdConnect(GoogleScheme.Name, "Google", options =>
    {
        options.Authority = "https://accounts.google.com";
        options.ClientId = googleClientId;
        options.ClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
        options.ResponseType = OpenIdConnectResponseType.Code; // authorization code flow
        options.CallbackPath = "/signin-google";              // skal stå i Google Cloud Console
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.MapInboundClaims = false;

        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("email");
        options.Scope.Add("profile");

        options.Events = new OpenIdConnectEvents
        {
            // Google har logget brugeren ind. Vi bytter Googles ID-token til vores egen JWT
            // hos User Service (via gatewayen), så brugeren får rolle og id fra vores system.
            OnTokenValidated = async context =>
            {
                var idToken = context.TokenEndpointResponse?.IdToken ?? context.ProtocolMessage.IdToken;
                var api = context.HttpContext.RequestServices.GetRequiredService<AuthApiClient>();

                var result = string.IsNullOrEmpty(idToken)
                    ? null
                    : await api.GoogleLoginAsync(idToken, context.HttpContext.RequestAborted);

                if (result is null)
                {
                    context.Fail("User Service afviste Google-login.");
                    return;
                }

                context.Principal = AuthApiClient.CreatePrincipal(result);
                context.Properties!.ExpiresUtc = result.ExpiresAt;

                // Kort bekræftelse på næste side (Shared/_Toast.cshtml), ligesom ved almindeligt login.
                var tempData = context.HttpContext.RequestServices
                    .GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context.HttpContext);
                tempData["Toast"] = $"Du er logget ind med Google. Velkommen, {AuthApiClient.FirstName(result.User.FullName)}!";
                tempData.Save();

                // Nye Google-kunder mangler fødselsdato og kørekort – send dem til "Udfyld profil".
                if (!result.User.ProfileComplete)
                    context.Properties.RedirectUri = AuthApiClient.CompleteProfileUrl;
            },

            // Bruger trykkede "annuller" hos Google, eller User Service afviste.
            OnRemoteFailure = context =>
            {
                context.Response.Redirect("/Account/Login?error=google");
                context.HandleResponse();
                return Task.CompletedTask;
            }
        };
    });
}

builder.Services.AddAuthorization();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Pæn side ved fejlkoder som 404 i stedet for browserens tomme side (Pages/StatusCode.cshtml).
app.UseStatusCodePagesWithReExecute("/status/{0}");

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();

app.Run();

// Navnet på Google-schemet, så login-siden kan tjekke om Google er slået til.
public static class GoogleScheme
{
    public const string Name = "Google";
}
