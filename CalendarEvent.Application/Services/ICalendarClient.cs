using CalendarEvent.Application.Services.Models;
using CalendarEvent.Domain.Entities;

namespace CalendarEvent.Application.Services
{
    public interface ICalendarClient
    {
        Task<CalendarTask> CreateTaskAsync(CalendarTask task, UserToken token, CancellationToken ct);

        Task<CalendarMeeting> CreateMeetingAsync(CalendarMeeting meeting, UserToken token, CancellationToken ct);

        Task<List<CalendarTask>> GetTasksAsync(DateTimeOffset date, UserToken token, CancellationToken ct);

        /// <summary>
        /// Gets all incomplete tasks for a specific date
        /// </summary>
        Task<List<GoogleTaskItem>> GetIncompleteTasksForDateAsync(DateTimeOffset date, UserToken token, CancellationToken ct);

        /// <summary>
        /// Updates a task's due date
        /// </summary>
        Task UpdateTaskDueDateAsync(string taskId, DateTimeOffset newDueDate, UserToken token, CancellationToken ct);
    }

    /// <summary>
    /// Represents a Google Task with its ID for updates
    /// </summary>
    public class GoogleTaskItem
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTimeOffset? Due { get; set; }
        public bool IsCompleted { get; set; }
    }
}
