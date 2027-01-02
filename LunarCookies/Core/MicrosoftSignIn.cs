using System.Reflection;
using Microsoft.Identity.Client;

namespace LunarCookies.Core;

internal static class MicrosoftSignIn
{
    private static readonly string? ClientId = NormalizeClientId(typeof(MicrosoftSignIn).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "MicrosoftClientId")?.Value);

    public static bool IsAvailable => ClientId != null;

    internal static string? NormalizeClientId(string? value) =>
        Guid.TryParse(value, out Guid id) && id != Guid.Empty ? id.ToString("D") : null;

    internal static IPublicClientApplication CreateClient(string? clientId)
    {
        string id = NormalizeClientId(clientId)
            ?? throw new InvalidOperationException("This build does not include Microsoft sign-in.");
        return PublicClientApplicationBuilder.Create(id)
            .WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.PersonalMicrosoftAccount)
            .WithRedirectUri("http://localhost")
            .Build();
    }

    public static async Task<MinecraftProfile> SignInAsync(CancellationToken ct)
    {
        // MSAL manages the system browser, PKCE and loopback redirect. Keep its cache in memory.
        var app = CreateClient(ClientId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var result = await app.AcquireTokenInteractive(new[] { "XboxLive.signin" })
                .WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(timeout.Token);
            return await CookieAuth.ProfileFromMsaAsync(result.AccessToken, "d=", timeout.Token);
        }
        catch (MsalException ex)
        {
            throw new CookieAuthException($"Microsoft sign-in did not finish ({ex.ErrorCode}). Check the app registration or try again.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new CookieAuthException("Microsoft sign-in was cancelled or timed out.");
        }
    }
}
