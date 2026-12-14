using CalendarEvent.Application.Services;
using CalendarEvent.Application.Services.Models;
using Microsoft.Extensions.Logging;

namespace CalendarEvent.Infrastructure.Telegram
{
    public class TelegramAuthService(
        IUserTokenStore tokenStore,
        IAuthUrlProvider authUrlProvider,
        IMessageSender messageSender,
        ILogger<TelegramAuthService> logger) : IAuthService
    {
        internal const string ExpiredAuthorizationMessage =
            "⚠️ Google больше не принимает сохранённый доступ к вашему календарю (доступ истёк или был отозван), " +
            "поэтому я не могу создавать и переносить задачи.\nОтправьте /login, чтобы подключить Google Календарь заново.";

        public async Task LoginAsync(string userId, long chatId, CancellationToken ct)
        {
            var existing = await tokenStore.GetAsync(userId, ct);
            if (existing != null)
            {
                await messageSender.SendMessageAsync(chatId, "Вы уже авторизованы. Если хотите выйти — /logout", null, ct);
                return;
            }

            var url = authUrlProvider.GetAuthorizationUrl(userId);
            var markup = new KeyboardMarkup("Войти через Google", url);
            await messageSender.SendMessageAsync(chatId,
                "Нажмите, чтобы войти через Google и связать свой календарь:", markup, ct);
        }

        public async Task LogoutAsync(string userId, CancellationToken ct)
        {
            await tokenStore.DeleteAsync(userId, ct);
        }

        public async Task HandleExpiredAuthorizationAsync(string userId, long chatId, CancellationToken ct)
        {
            // Delete first: a dead token must not be retried every night, and /login refuses to run
            // while a token is stored ("Вы уже авторизованы").
            await tokenStore.DeleteAsync(userId, ct);

            try
            {
                await messageSender.SendMessageAsync(chatId, ExpiredAuthorizationMessage, null, ct);
            }
            catch (Exception ex)
            {
                // e.g. the user blocked the bot; the token is already gone, so nothing will retry.
                logger.LogWarning(ex, "Could not tell user {UserId} to run /login again", userId);
            }
        }
    }
}
