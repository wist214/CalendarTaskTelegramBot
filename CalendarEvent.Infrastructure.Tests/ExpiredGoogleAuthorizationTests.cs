using System.Net;
using System.Text;
using CalendarEvent.Application.Services;
using CalendarEvent.Application.Services.Models;
using CalendarEvent.Infrastructure.Calendar;
using CalendarEvent.Infrastructure.Telegram;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace CalendarEvent.Infrastructure.Tests
{
    /// <summary>
    /// A dead Google refresh token must turn into one "/login again" message and a removed token,
    /// not a daily exception (see MoveUnfinishedTasks).
    /// </summary>
    [TestFixture]
    [NonParallelizable] // sets GOOGLE_* environment variables
    public class ExpiredGoogleAuthorizationTests
    {
        private const string UserId = "123456789";
        private const long ChatId = 123456789;

        [SetUp]
        public void Setup()
        {
            Environment.SetEnvironmentVariable("GOOGLE_CLIENT_ID", "test-client-id");
            Environment.SetEnvironmentVariable("GOOGLE_CLIENT_SECRET", "test-client-secret");
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable("GOOGLE_CLIENT_ID", null);
            Environment.SetEnvironmentVariable("GOOGLE_CLIENT_SECRET", null);
        }

        // ===== GoogleCalendarClient =====

        [Test]
        public void GoogleCalendarClient_InvalidGrantOnRefresh_ThrowsCalendarAuthorizationExpired()
        {
            var tokenEndpoint = new StubTokenEndpoint(HttpStatusCode.BadRequest,
                "{\"error\":\"invalid_grant\",\"error_description\":\"Bad Request\"}");
            var client = CreateClient(tokenEndpoint);

            var ex = Assert.ThrowsAsync<CalendarAuthorizationExpiredException>(() =>
                client.GetIncompleteTasksForDateAsync(DateTimeOffset.UtcNow, ExpiredAccessToken(), CancellationToken.None));

            Assert.That(ex!.InnerException, Is.InstanceOf<TokenResponseException>());
            Assert.That(tokenEndpoint.Requests, Is.EqualTo(1), "the refresh must be attempted exactly once");
        }

        [Test]
        public void GoogleCalendarClient_InvalidGrantOnRefresh_IsMappedForEveryOperation()
        {
            var client = CreateClient(new StubTokenEndpoint(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}"));
            var token = ExpiredAccessToken();

            Assert.ThrowsAsync<CalendarAuthorizationExpiredException>(() =>
                client.UpdateTaskDueDateAsync("task-id", DateTimeOffset.UtcNow, token, CancellationToken.None));
            Assert.ThrowsAsync<CalendarAuthorizationExpiredException>(() =>
                client.CreateTaskAsync(new Domain.Entities.CalendarTask("t", null, false), token, CancellationToken.None));
        }

        [Test]
        public void GoogleCalendarClient_OtherTokenErrors_AreNotTreatedAsExpiredAuthorization()
        {
            var client = CreateClient(new StubTokenEndpoint(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\"}"));

            Assert.ThrowsAsync<TokenResponseException>(() =>
                client.GetIncompleteTasksForDateAsync(DateTimeOffset.UtcNow, ExpiredAccessToken(), CancellationToken.None));
        }

        [Test]
        public void IsInvalidGrant_UnwrapsAggregateException()
        {
            var invalidGrant = new TokenResponseException(new TokenErrorResponse { Error = "invalid_grant" }, HttpStatusCode.BadRequest);

            Assert.That(GoogleCalendarClient.IsInvalidGrant(new AggregateException(invalidGrant)), Is.True);
            Assert.That(GoogleCalendarClient.IsInvalidGrant(new InvalidOperationException("x")), Is.False);
        }

        // ===== TelegramAuthService =====

        [Test]
        public async Task HandleExpiredAuthorization_RemovesTokenAndAsksForLoginOnce()
        {
            var store = new InMemoryTokenStore();
            await store.StoreAsync(UserId, ExpiredAccessToken(), CancellationToken.None);
            var sender = new RecordingSender();
            var service = CreateAuthService(store, sender);

            await service.HandleExpiredAuthorizationAsync(UserId, ChatId, CancellationToken.None);

            Assert.That(await store.GetAsync(UserId, CancellationToken.None), Is.Null);
            Assert.That(sender.Messages, Has.Count.EqualTo(1));
            Assert.That(sender.Messages[0].ChatId, Is.EqualTo(ChatId));
            Assert.That(sender.Messages[0].Text, Does.Contain("/login"));
        }

        [Test]
        public async Task Login_AfterExpiredAuthorization_SendsGoogleLink()
        {
            // Before the fix /login answered "Вы уже авторизованы" while the dead token was still stored.
            var store = new InMemoryTokenStore();
            await store.StoreAsync(UserId, ExpiredAccessToken(), CancellationToken.None);
            var sender = new RecordingSender();
            var service = CreateAuthService(store, sender);

            await service.HandleExpiredAuthorizationAsync(UserId, ChatId, CancellationToken.None);
            await service.LoginAsync(UserId, ChatId, CancellationToken.None);

            var loginReply = sender.Messages.Last();
            Assert.That(loginReply.Markup, Is.Not.Null);
            Assert.That(loginReply.Markup!.Url, Is.EqualTo("https://auth.example/" + UserId));
        }

        [Test]
        public async Task HandleExpiredAuthorization_WhenTelegramFails_StillRemovesTokenAndDoesNotThrow()
        {
            var store = new InMemoryTokenStore();
            await store.StoreAsync(UserId, ExpiredAccessToken(), CancellationToken.None);
            var service = CreateAuthService(store, new RecordingSender { Fail = true });

            Assert.DoesNotThrowAsync(() => service.HandleExpiredAuthorizationAsync(UserId, ChatId, CancellationToken.None));
            Assert.That(await store.GetAsync(UserId, CancellationToken.None), Is.Null);
        }

        // ===== Helpers =====

        private static UserToken ExpiredAccessToken()
            => new("old-access-token", "dead-refresh-token", DateTime.UtcNow.AddHours(-1));

        private static GoogleCalendarClient CreateClient(StubTokenEndpoint tokenEndpoint)
            => new(NullLogger<GoogleCalendarClient>.Instance) { TokenHttpClientFactory = tokenEndpoint };

        private static TelegramAuthService CreateAuthService(IUserTokenStore store, IMessageSender sender)
            => new(store, new StubAuthUrlProvider(), sender, NullLogger<TelegramAuthService>.Instance);

        /// <summary>Stands in for https://oauth2.googleapis.com/token.</summary>
        private sealed class StubTokenEndpoint(HttpStatusCode status, string body) : HttpMessageHandler, Google.Apis.Http.IHttpClientFactory
        {
            public int Requests { get; private set; }

            public ConfigurableHttpClient CreateHttpClient(CreateHttpClientArgs args)
            {
                var client = new ConfigurableHttpClient(new ConfigurableMessageHandler(this));
                foreach (var initializer in args.Initializers)
                {
                    initializer.Initialize(client);
                }
                return client;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests++;
                return Task.FromResult(new HttpResponseMessage(status)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
            }
        }

        private sealed class InMemoryTokenStore : IUserTokenStore
        {
            private readonly Dictionary<string, UserToken> _tokens = new();

            public Task StoreAsync(string userId, UserToken tokens, CancellationToken ct)
            {
                _tokens[userId] = tokens;
                return Task.CompletedTask;
            }

            public Task<UserToken?> GetAsync(string userId, CancellationToken ct)
                => Task.FromResult(_tokens.TryGetValue(userId, out var token) ? token : null);

            public Task DeleteAsync(string userId, CancellationToken ct)
            {
                _tokens.Remove(userId);
                return Task.CompletedTask;
            }
        }

        private sealed class RecordingSender : IMessageSender
        {
            public bool Fail { get; init; }
            public List<(long ChatId, string Text, KeyboardMarkup? Markup)> Messages { get; } = new();

            public Task SendMessageAsync(long chatId, string message, KeyboardMarkup? markup, CancellationToken ct = default)
            {
                if (Fail)
                {
                    throw new HttpRequestException("Forbidden: bot was blocked by the user");
                }

                Messages.Add((chatId, message, markup));
                return Task.CompletedTask;
            }
        }

        private sealed class StubAuthUrlProvider : IAuthUrlProvider
        {
            public string GetAuthorizationUrl(string userId) => "https://auth.example/" + userId;
        }
    }
}
