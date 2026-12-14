using System.Security.Authentication;
using CalendarEvent.Application.Commands;
using CalendarEvent.Application.Notifications;
using CalendarEvent.Application.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace CalendarEvent.Application.Handlers
{
    public class CreateCalendarItemHandler(ICalendarEventStore calendarEventStore, IMediator mediator, IAuthService authService, ILogger<CreateCalendarItemHandler> logger) : IRequestHandler<CreateCalendarItemCommand>
    {
        public async Task Handle(CreateCalendarItemCommand request, CancellationToken cancellationToken)
        {
            try
            {
                var result = await calendarEventStore.CreateAsync(request.UserId, request.Title, cancellationToken);

                logger.LogInformation($"Request={request?.ChatId}, {request?.Title}, {request?.UserId}");
                
                await mediator.Publish(new CalendarItemCreatedNotification(
                    request.UserId,
                    request.ChatId,
                    result.Title,
                    result.Type,
                    result.Start
                ), cancellationToken);
            }
            catch (CalendarAuthorizationExpiredException ex)
            {
                // The stored Google token is dead: forget it so /login works again, and tell the user.
                logger.LogWarning("Google rejected the stored token of user {UserId} ({Reason}); asking for /login",
                    request.UserId, ex.InnerException?.Message ?? ex.Message);
                await authService.HandleExpiredAuthorizationAsync(request.UserId, request.ChatId, cancellationToken);
            }
            catch (AuthenticationException ex)
            {
                var errorMessage = "Необходимо авторизоваться для создания события в календаре (/login)";
                await mediator.Publish(new CalendarItemFailedNotification(
                    request.UserId,
                    request.ChatId,
                    request.Title,
                    errorMessage
                ), cancellationToken);

                logger.LogError($"Error - {ex.Message}");
            }
            catch (Exception ex)
            {
                var errorMessage = "Что-то уж совсем странное произошло, даже не знаю, что ты сделал(а), но ничего не создалось";
                logger.LogError($"Ошибка при создании события в календаре для пользователя {request.UserId} в чате {request.ChatId}, ex={ex}");
                await mediator.Publish(new CalendarItemFailedNotification(
                    request.UserId,
                    request.ChatId,
                    request.Title,
                    errorMessage
                ), cancellationToken);

                logger.LogError($"Error - {ex.Message}");
            }
        }
    }
}
