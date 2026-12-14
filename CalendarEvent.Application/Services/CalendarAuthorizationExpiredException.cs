using System.Security.Authentication;

namespace CalendarEvent.Application.Services
{
    /// <summary>
    /// The calendar provider rejected the user's stored refresh token (Google answers "invalid_grant":
    /// the grant was revoked, expired or the password changed). Retrying cannot help; the stored token
    /// has to be dropped and the user has to run /login again.
    /// </summary>
    public class CalendarAuthorizationExpiredException(string message, Exception? innerException = null)
        : AuthenticationException(message, innerException)
    {
    }
}
