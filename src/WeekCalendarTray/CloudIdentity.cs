using Google.Apis.Auth;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Microsoft.Identity.Client;
using System.IO;
using System.Text;
using System.Text.Json;

namespace WeekCalendarTray;

internal sealed record ClientSettings(string GoogleId, string GoogleDesktopSecret, string MicrosoftId)
{
    internal static readonly ClientSettings Current = Read();

    private static ClientSettings Read()
    {
        try
        {
            using var stream = typeof(ClientSettings).Assembly.GetManifestResourceStream("CalendarOAuth.json");
            if (stream != null && JsonSerializer.Deserialize<ClientSettings>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) is { } config)
                return config;
        }
        catch (JsonException) { }
        return new("", "", "");
    }

    internal bool Ready(Service provider) => provider == Service.Microsoft
        ? Guid.TryParse(MicrosoftId, out var guid) && guid != Guid.Empty
        : GoogleId?.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) == true &&
          !string.IsNullOrWhiteSpace(GoogleDesktopSecret);
}

internal sealed class ReconnectRequired : Exception;

internal static class CloudIdentity
{
    private static byte[] Serialize(TokenResponse token) =>
        Encoding.UTF8.GetBytes(Google.Apis.Json.NewtonsoftJsonSerializer.Instance.Serialize(token));

    private static ClientSettings Settings => ClientSettings.Current;
    private static readonly string[] GraphScopes = ["Calendars.ReadWrite"];

    private static PkceGoogleAuthorizationCodeFlow GoogleFlow() => new(
        new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new ClientSecrets { ClientId = Settings.GoogleId, ClientSecret = Settings.GoogleDesktopSecret },
            Scopes = ["openid", "email", "https://www.googleapis.com/auth/calendar.events",
                "https://www.googleapis.com/auth/calendar.calendarlist.readonly"],
            Prompt = "select_account consent",
            DataStore = null
        });

    // Each account has its own in-memory MSAL cache. Only the encrypted vault persists it.
    private sealed class MicrosoftSession
    {
        internal readonly IPublicClientApplication Client = PublicClientApplicationBuilder.Create(Settings.MicrosoftId)
            .WithAuthority("https://login.microsoftonline.com/common")
            .WithRedirectUri("http://localhost").Build();
        internal byte[] Cache;
        internal MicrosoftSession(byte[] cache)
        {
            Cache = cache;
            Client.UserTokenCache.SetBeforeAccess(args =>
            {
                if (Cache.Length > 0) args.TokenCache.DeserializeMsalV3(Cache, shouldClearExistingCache: true);
            });
            Client.UserTokenCache.SetAfterAccess(args =>
            {
                if (args.HasStateChanged) Cache = args.TokenCache.SerializeMsalV3();
            });
        }
    }

    internal static async Task<ConnectedAccount> ConnectAsync(Service provider, CancellationToken ct)
    {
        if (!Settings.Ready(provider)) throw new InvalidOperationException();
        if (provider == Service.Google)
        {
            using var flow = GoogleFlow();
            var auth = new AuthorizationCodeInstalledApp(flow, new LocalServerCodeReceiver());
            var user = await auth.AuthorizeAsync(Guid.NewGuid().ToString("N"), ct);
            if (string.IsNullOrEmpty(user.Token.RefreshToken)) throw new ReconnectRequired();
            var identity = await GoogleJsonWebSignature.ValidateAsync(user.Token.IdToken,
                new GoogleJsonWebSignature.ValidationSettings { Audience = [Settings.GoogleId] });
            return new(provider, identity.Subject, identity.Email ?? "Google Calendar",
                Serialize(user.Token));
        }
        var session = new MicrosoftSession([]);
        var result = await session.Client.AcquireTokenInteractive(GraphScopes)
            .WithUseEmbeddedWebView(false).WithPrompt(Prompt.SelectAccount).ExecuteAsync(ct);
        return new(provider, result.Account.HomeAccountId.Identifier, result.Account.Username, session.Cache);
    }

    internal static async Task<(ConnectedAccount Account, string Token)> AccessAsync(ConnectedAccount a, CancellationToken ct)
    {
        if (!Settings.Ready(a.Provider)) throw new ReconnectRequired();
        try
        {
            if (a.Provider == Service.Google)
            {
                using var flow = GoogleFlow();
                var token = Google.Apis.Json.NewtonsoftJsonSerializer.Instance.Deserialize<TokenResponse>(Encoding.UTF8.GetString(a.Credential)) ?? throw new ReconnectRequired();
                var user = new UserCredential(flow, a.Subject, token);
                var access = await user.GetAccessTokenForRequestAsync(null, ct);
                return (a with { Credential = Serialize(user.Token) }, access);
            }
            var session = new MicrosoftSession(a.Credential);
            var identity = await session.Client.GetAccountAsync(a.Subject) ?? throw new ReconnectRequired();
            var result = await session.Client.AcquireTokenSilent(GraphScopes, identity).ExecuteAsync(ct);
            if (result.Account.HomeAccountId.Identifier != a.Subject) throw new ReconnectRequired();
            return (a with { Credential = session.Cache }, result.AccessToken);
        }
        catch (MsalUiRequiredException) { throw new ReconnectRequired(); }
        catch (TokenResponseException error) when (error.Error?.Error is "invalid_grant" or "invalid_client")
        { throw new ReconnectRequired(); }
    }
}
