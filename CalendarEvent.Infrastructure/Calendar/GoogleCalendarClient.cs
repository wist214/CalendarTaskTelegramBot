using CalendarEvent.Application.Services;
using CalendarEvent.Application.Services.Models;
using CalendarEvent.Domain.Entities;
using CalendarEvent.Infrastructure.Settings;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Requests;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Google.Apis.Tasks.v1;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic;

namespace CalendarEvent.Infrastructure.Calendar
{
    public class GoogleCalendarClient(ILogger<GoogleCalendarClient> logger) : ICalendarClient
    {
        private readonly GoogleSettings _settings = new();

        public async Task<CalendarTask> CreateTaskAsync(CalendarTask task, UserToken token, CancellationToken ct)
        {
            try
            {
                var tasksService = await InitializeTaskService(token, ct);

                var gTask = new Google.Apis.Tasks.v1.Data.Task
                {
                    Title = task.Title,
                };

                if (task.Due != null)
                {
                    gTask.Due = task.Due.Value.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
                }

                var created = await tasksService.Tasks.Insert(gTask, "@default").ExecuteAsync(ct);

                var dueDate = DateTime.TryParse(created.Due, out var dt) ? new DateTimeOffset(dt) : (DateTimeOffset?)null;

                return new CalendarTask(created.Title, dueDate, false);
            }
            catch (Exception ex) when (IsInvalidGrant(ex))
            {
                throw ExpiredAuthorization(ex);
            }
            catch (Exception ex)
            {
                logger.LogError($"An error occurred while creating a meeting, ex={ex}");
                throw;
            }
        }

        public async Task<CalendarMeeting> CreateMeetingAsync(CalendarMeeting meeting, UserToken token, CancellationToken ct)
        {
            try
            {
                var service = await InitializeCalendarService(token, ct);

                var settings = await service.Settings.Get("timezone").ExecuteAsync(ct);
                var tz = TimeZoneInfo.FindSystemTimeZoneById(settings.Value);
                var correctedStart = ConvertToDateTimeOffset(meeting.Start.DateTime, tz);
                var correctedEnd = correctedStart.AddHours(1);

                var gEvent = new Event
                {
                    Summary = meeting.Title,
                    Start = new EventDateTime { DateTimeDateTimeOffset= correctedStart},
                    End = new EventDateTime { DateTimeDateTimeOffset= correctedEnd }
                };

                var created = await service.Events.Insert(gEvent, "primary").ExecuteAsync(ct);

                logger.LogInformation($" [1]{created.Start}, [2]{created.Start.DateTimeDateTimeOffset.Value}, [3]{created.Start.DateTimeDateTimeOffset.Value.LocalDateTime}, [4]{created.Start.DateTimeDateTimeOffset.Value.DateTime}, [5]{created.Start.DateTime}");
                return new CalendarMeeting(meeting.Title, created.Start.DateTimeDateTimeOffset.Value.DateTime, created.End.DateTimeDateTimeOffset.Value.DateTime);
            }
            catch (Exception ex) when (IsInvalidGrant(ex))
            {
                throw ExpiredAuthorization(ex);
            }
            catch (Exception ex)
            {
                logger.LogError($"An error occurred while creating a meeting, ex={ex}");
                throw;
            }
        }

        public Task<List<CalendarTask>> GetTasksAsync(DateTimeOffset date, UserToken token, CancellationToken ct)
        {
            throw new NotImplementedException();
        }

        public async Task<List<GoogleTaskItem>> GetIncompleteTasksForDateAsync(DateTimeOffset date, UserToken token, CancellationToken ct)
        {
            try
            {
                var tasksService = await InitializeTaskService(token, ct);

                // Get all tasks from the default task list
                var request = tasksService.Tasks.List("@default");
                request.ShowCompleted = true;
                request.ShowHidden = false;
                
                var tasks = await request.ExecuteAsync(ct);
                var result = new List<GoogleTaskItem>();

                if (tasks.Items == null)
                    return result;

                var targetDate = date.Date;

                foreach (var task in tasks.Items)
                {
                    // Skip completed tasks
                    if (task.Status == "completed")
                        continue;

                    // Check if task has a due date
                    if (string.IsNullOrEmpty(task.Due))
                        continue;

                    // Parse due date
                    if (DateTime.TryParse(task.Due, out var dueDate))
                    {
                        // Check if the task is due on the target date
                        if (dueDate.Date == targetDate)
                        {
                            result.Add(new GoogleTaskItem
                            {
                                Id = task.Id,
                                Title = task.Title,
                                Due = dueDate,
                                IsCompleted = task.Status == "completed"
                            });
                        }
                    }
                }

                logger.LogInformation("Found {Count} incomplete tasks for {Date}", result.Count, targetDate);
                return result;
            }
            catch (Exception ex) when (IsInvalidGrant(ex))
            {
                throw ExpiredAuthorization(ex);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error getting incomplete tasks for date {Date}", date);
                throw;
            }
        }

        public async Task UpdateTaskDueDateAsync(string taskId, DateTimeOffset newDueDate, UserToken token, CancellationToken ct)
        {
            try
            {
                var tasksService = await InitializeTaskService(token, ct);

                // Get the existing task
                var existingTask = await tasksService.Tasks.Get("@default", taskId).ExecuteAsync(ct);

                // Update only the due date
                existingTask.Due = newDueDate.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

                // Update the task
                await tasksService.Tasks.Update(existingTask, "@default", taskId).ExecuteAsync(ct);

                logger.LogInformation("Updated task {TaskId} due date to {NewDueDate}", taskId, newDueDate);
            }
            catch (Exception ex) when (IsInvalidGrant(ex))
            {
                throw ExpiredAuthorization(ex);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error updating task {TaskId} due date", taskId);
                throw;
            }
        }

        private DateTimeOffset ConvertToDateTimeOffset(DateTime dateTime, TimeZoneInfo tz)
        {
            var offset = tz.GetUtcOffset(dateTime);
            return new DateTimeOffset(dateTime, offset);
        }

        private async Task<CalendarService> InitializeCalendarService(UserToken token, CancellationToken ct)
        {
            var creds = await CreateCredentialAsync(token, ct);
            return new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = creds,
                ApplicationName = _settings.ApplicationName
            });
        }

        private async Task<TasksService> InitializeTaskService(UserToken token, CancellationToken ct)
        {
            var creds = await CreateCredentialAsync(token, ct);

            return new TasksService(new BaseClientService.Initializer
            {
                HttpClientInitializer = creds,
                ApplicationName = _settings.ApplicationName
            });
        }

        private async Task<UserCredential> CreateCredentialAsync(UserToken token, CancellationToken ct)
        {
            var tokenResponse = new TokenResponse
            {
                AccessToken = token.AccessToken,
                RefreshToken = token.RefreshToken,
                IssuedUtc = DateTime.UtcNow,
                ExpiresInSeconds = (long)Math.Max(0, (token.ExpiresAt - DateTime.UtcNow).TotalSeconds)
            };

            var flow = CreateFlow();

            var credential = new UserCredential(flow, "user", tokenResponse);

            var expiresAtUtc = tokenResponse.IssuedUtc.AddSeconds(tokenResponse.ExpiresInSeconds.Value);
            if (DateTime.UtcNow >= expiresAtUtc.AddSeconds(-60))
            {
                // A dead refresh token surfaces here as TokenResponseException("invalid_grant");
                // the public methods turn it into CalendarAuthorizationExpiredException.
                var success = await credential.RefreshTokenAsync(ct);
                if (!success)
                {
                    throw new InvalidOperationException("Не удалось обновить access token через refresh token");
                }
            }

            return credential;
        }

        private UserCredential CreateCredential(UserToken token)
        {
            var tokenResponse = new TokenResponse
            {
                AccessToken = token.AccessToken,
                RefreshToken = token.RefreshToken,
                IssuedUtc = DateTime.UtcNow,
                ExpiresInSeconds = (long)Math.Max(0, (token.ExpiresAt - DateTime.UtcNow).TotalSeconds)
            };


            var flow = CreateFlow();
            return new UserCredential(flow, "user", tokenResponse);
        }

        /// <summary>
        /// Google's token endpoint answers "invalid_grant" when the refresh token was revoked or expired.
        /// The old sync-over-async refresh wrapped it in an AggregateException, so unwrap that too.
        /// </summary>
        internal static bool IsInvalidGrant(Exception ex)
        {
            if (ex is AggregateException aggregate)
            {
                return aggregate.Flatten().InnerExceptions.Any(IsInvalidGrant);
            }

            return ex is TokenResponseException tokenError
                   && string.Equals(tokenError.Error?.Error, "invalid_grant", StringComparison.Ordinal);
        }

        private static CalendarAuthorizationExpiredException ExpiredAuthorization(Exception ex)
            => new("Google rejected the stored refresh token (invalid_grant); the user has to /login again.", ex);

        /// <summary>Test seam: lets tests stand in for Google's token endpoint.</summary>
        internal Google.Apis.Http.IHttpClientFactory? TokenHttpClientFactory { get; init; }

        private GoogleAuthorizationCodeFlow CreateFlow()
        {
            var initializer = new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _settings.ClientId,
                    ClientSecret = _settings.ClientSecret,
                },
                Scopes = new[]
                {
                    CalendarService.Scope.Calendar,
                    TasksService.Scope.Tasks,
                    TasksService.Scope.TasksReadonly
                },
                Prompt = "consent",
            };

            if (TokenHttpClientFactory != null)
            {
                initializer.HttpClientFactory = TokenHttpClientFactory;
            }

            return new GoogleAuthorizationCodeFlow(initializer);
        }
    }
}
