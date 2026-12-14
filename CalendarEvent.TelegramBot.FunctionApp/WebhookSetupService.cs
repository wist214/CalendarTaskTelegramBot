using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;

namespace CalendarEvent.TelegramBot.FunctionApp
{
    public class WebhookSetupService : IHostedService
    {
        private readonly ITelegramBotClient _bot;
        private readonly string _webhookUrl;
        private readonly ILogger<WebhookSetupService> _logger;

        public WebhookSetupService(ITelegramBotClient bot, ILogger<WebhookSetupService> logger)
        {
            _bot = bot;
            _webhookUrl = Environment.GetEnvironmentVariable("WEBHOOK_URL");
            _logger = logger;
            _logger.LogInformation($"webhookURL was retrieved WebHookUrl={_webhookUrl}");
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Устанавливаем webhook один раз при старте
                await _bot.SetWebhook(
                    url: _webhookUrl,
                    allowedUpdates: Array.Empty<UpdateType>(), // все апдейты
                    cancellationToken: cancellationToken
                );

                _logger.LogInformation("Telegram bot webhook set successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError($"An error occurred while setting telegram bot webhook. ex={ex.Message}");
            }
           
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
