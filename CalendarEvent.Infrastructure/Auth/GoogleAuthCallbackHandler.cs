using CalendarEvent.Application.Services;
using CalendarEvent.Application.Services.Models;
using CalendarEvent.Infrastructure.Settings;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalendarEvent.Infrastructure.Auth
{
    public class GoogleAuthCallbackHandler(
        IUserTokenStore tokenStore,
        IMessageSender telegram,
        ILogger<GoogleAuthCallbackHandler> logger)
        : IAuthCallbackHandler
    {
        private readonly GoogleSettings _settings = new();

        public async Task HandleCallbackAsync(string code, string state, CancellationToken ct)
        {
            try
            {
                // Build redirect URI the same way as GoogleAuthUrlProvider
                var host = Environment.GetEnvironmentVariable("MY_WEBSITE_HOSTNAME");
                var redirectUri = $"https://{host}/api/oauth2callback";

                logger.LogInformation("GoogleAuthCallbackHandler works, code={Code}, state={State}, redirectUri={RedirectUri}", 
                    code, state, redirectUri);
                    
                var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
                {
                    ClientSecrets = new ClientSecrets
                    {
                        ClientId = _settings.ClientId,
                        ClientSecret = _settings.ClientSecret!
                    }
                });

                var token = await flow.ExchangeCodeForTokenAsync(
                    userId: state,
                    code: code,
                    redirectUri: redirectUri,
                    CancellationToken.None);

                var tokens = new UserToken(
                    token.AccessToken!,
                    token.RefreshToken!,
                    DateTime.UtcNow.AddSeconds(token.ExpiresInSeconds ?? 3600));

                await tokenStore.StoreAsync(state, tokens, CancellationToken.None);

                // 3) Уведомляем пользователя в Telegram
                if (long.TryParse(state, out var chatId))
                {
                    await telegram.SendMessageAsync(chatId, "✅ Вы успешно авторизовались и теперь я могу создавать задачи в вашем Google Календаре!", null,
                        ct
                    );
                }

                logger.LogInformation($"GoogleAuthCallbackHandler finished");
            }
            catch (Exception e)
            {
                logger.LogInformation($"GoogleAuthCallbackHandler error ex={e.Message}");
                logger.LogError($"GoogleAuthCallbackHandler error ex={e.Message}");
                throw;
            }
        }
    }
}
