namespace CalendarEvent.Application.Services
{
    public interface IAuthService
    {
        Task LoginAsync(string userId, long chatId, CancellationToken ct);
        Task LogoutAsync(string userId, CancellationToken ct);

        /// <summary>
        /// Forgets a token the calendar provider no longer accepts and asks the user (once) to run /login again.
        /// </summary>
        Task HandleExpiredAuthorizationAsync(string userId, long chatId, CancellationToken ct);
    }
}
