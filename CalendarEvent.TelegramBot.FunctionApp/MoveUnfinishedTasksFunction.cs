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

        public MoveUnfinishedTasksFunction(
            ILogger<MoveUnfinishedTasksFunction> logger,
            IUserTokenRepository userTokenRepository,
            ICalendarClient calendarClient)
        {
            _logger = logger;
            _userTokenRepository = userTokenRepository;
            _calendarClient = calendarClient;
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
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, "Failed to move task '{Title}' for user {UserId}", 
                                    task.Title, userId);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing tasks for user {UserId}", userId);
                    }
                }

                _logger.LogInformation(
                    "MoveUnfinishedTasks completed. Processed {UserCount} users, moved {TaskCount} tasks",
                    userCount, totalTasksMoved);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MoveUnfinishedTasks function failed");
                throw;
            }
        }
    }
}
