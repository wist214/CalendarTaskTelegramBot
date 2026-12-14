using CalendarEvent.Application.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace CalendarEvent.TelegramBot.FunctionApp
{
    /// <summary>
    /// Timer-triggered function that moves unfinished tasks from today to tomorrow.
    /// Runs at 23:55 every day (5 minutes before midnight).
    /// </summary>
    public class MoveUnfinishedTasksFunction
    {
        private readonly ILogger<MoveUnfinishedTasksFunction> _logger;
        private readonly IUserTokenRepository _userTokenRepository;
        private readonly ICalendarClient _calendarClient;
        private readonly IAuthService _authService;

        public MoveUnfinishedTasksFunction(
            ILogger<MoveUnfinishedTasksFunction> logger,
            IUserTokenRepository userTokenRepository,
            ICalendarClient calendarClient,
            IAuthService authService)
        {
            _logger = logger;
            _userTokenRepository = userTokenRepository;
            _calendarClient = calendarClient;
            _authService = authService;
        }

        /// <summary>
        /// Runs at 23:55 every day to move unfinished tasks to tomorrow.
        /// CRON: "0 55 23 * * *" = At 23:55:00 every day
        /// </summary>
        [Function("MoveUnfinishedTasks")]
        public async Task Run([TimerTrigger("0 55 23 * * *")] TimerInfo timerInfo, CancellationToken ct)
        {
            _logger.LogInformation("MoveUnfinishedTasks function started at: {Time}", DateTime.UtcNow);

            try
            {
                var today = DateTimeOffset.Now.Date;
                var tomorrow = today.AddDays(1).AddHours(12); // Set to noon tomorrow

                // Get all registered users
                var userIds = await _userTokenRepository.GetAllUserIdsAsync(ct);
                var userCount = 0;
                var totalTasksMoved = 0;
                var expiredUserCount = 0;

                foreach (var userId in userIds)
                {
                    try
                    {
                        var token = await _userTokenRepository.GetAsync(userId, ct);
                        if (token == null)
                        {
                            _logger.LogWarning("No token found for user {UserId}", userId);
                            continue;
                        }

                        userCount++;

                        // Get incomplete tasks for today
                        var incompleteTasks = await _calendarClient.GetIncompleteTasksForDateAsync(today, token, ct);

                        if (incompleteTasks.Count == 0)
                        {
                            _logger.LogDebug("No incomplete tasks for user {UserId}", userId);
                            continue;
                        }

                        _logger.LogInformation("Found {Count} incomplete tasks for user {UserId}", 
                            incompleteTasks.Count, userId);

                        // Move each task to tomorrow
                        foreach (var task in incompleteTasks)
                        {
                            try
                            {
                                await _calendarClient.UpdateTaskDueDateAsync(task.Id, tomorrow, token, ct);
                                totalTasksMoved++;
                                
                                _logger.LogInformation("Moved task '{Title}' to tomorrow for user {UserId}", 
                                    task.Title, userId);
                            }
                            catch (Exception ex) when (ex is not CalendarAuthorizationExpiredException)
                            {
                                _logger.LogError(ex, "Failed to move task '{Title}' for user {UserId}",
                                    task.Title, userId);
                            }
                        }
                    }
                    catch (CalendarAuthorizationExpiredException ex)
                    {
                        // Expected when the user revoked access or the grant expired: not an error, and
                        // retrying tomorrow cannot help. Drop the token and ask the user to /login once.
                        expiredUserCount++;
                        _logger.LogWarning(
                            "Google rejected the stored token of user {UserId} ({Reason}); removing it and asking for /login",
                            userId, ex.InnerException?.Message ?? ex.Message);

                        // Tokens are keyed by Telegram user id, which is also the private chat id
                        // (GoogleAuthCallbackHandler relies on the same mapping).
                        if (long.TryParse(userId, out var chatId))
                        {
                            await _authService.HandleExpiredAuthorizationAsync(userId, chatId, ct);
                        }
                        else
                        {
                            await _userTokenRepository.DeleteAsync(userId, ct);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing tasks for user {UserId}", userId);
                    }
                }

                _logger.LogInformation(
                    "MoveUnfinishedTasks completed. Processed {UserCount} users, moved {TaskCount} tasks, " +
                    "{ExpiredUserCount} users must /login again",
                    userCount, totalTasksMoved, expiredUserCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MoveUnfinishedTasks function failed");
                throw;
            }
        }
    }
}
