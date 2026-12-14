using System.ClientModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalendarEvent.Application.Services;
using CalendarEvent.Application.Services.Models;
using CalendarEvent.Domain.Entities;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;

namespace CalendarEvent.Infrastructure.Calendar
{
    public class OpenAiCalendarEntryParser : ICalendarEntryParser
    {
        private readonly ILogger<OpenAiCalendarEntryParser> _logger;
        private readonly ChatClient _chatClient;

        public OpenAiCalendarEntryParser(ILogger<OpenAiCalendarEntryParser> logger)
        {
            _logger = logger;
            
            var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY") 
                ?? throw new InvalidOperationException("OPENAI_API_KEY environment variable is required");
            
            var client = new OpenAIClient(apiKey);
            _chatClient = client.GetChatClient("gpt-4o-mini");
        }

        public async Task<CalendarEntryParseResult> ParseAsync(string message, CancellationToken ct)
        {
            try
            {
                _logger.LogInformation("Parsing message with OpenAI: {Message}", message);

                var today = DateTime.Today;
                var currentTime = DateTime.Now;
                var dayOfWeek = today.DayOfWeek;

                var systemPrompt = $$"""
                    You are a calendar entry parser. Parse the user's message and extract calendar event information.
                    
                    Current date: {{today:yyyy-MM-dd}} ({{dayOfWeek}})
                    Current time: {{currentTime:HH:mm}}
                    
                    Rules:
                    1. If the message contains a specific time (like "в 15", "на 15", "15:00", "в 3 часа", "at 3pm"), it's a MEETING
                    2. If the message has NO specific time mentioned, it's a TASK
                    3. For MEETINGS: If no date is specified, use today's date ({{today:yyyy-MM-dd}})
                    4. For TASKS: If no date is specified, set date to null (task without due date)
                    5. "на 15" means "at 15:00" (3 PM) - this IS a specific time, so it's a MEETING
                    6. "завтра" = tomorrow, "послезавтра" = day after tomorrow
                    7. Days of week in Russian: понедельник (Monday), вторник (Tuesday), среда (Wednesday), четверг (Thursday), пятница (Friday), суббота (Saturday), воскресенье (Sunday)
                    8. Meeting duration is always 1 hour
                    9. Extract the title by removing date/time references from the message. Capitalize the first letter.
                    
                    IMPORTANT for determining type and date:
                    - "Данек на 15" → MEETING (has time "на 15" = at 15:00), date = today
                    - "Купить молоко завтра" → TASK (has date but NO time), date = tomorrow
                    - "Купить молоко" → TASK (no date, no time), date = null (no due date!)
                    - "Встреча в 14:30" → MEETING (has time), date = today
                    
                    Respond ONLY with valid JSON in this exact format, no markdown, no explanation:
                    {"type": "meeting" or "task", "title": "extracted title without date/time words", "date": "YYYY-MM-DD" or null (null only for tasks without date!), "time": "HH:mm" (only for meetings, null for tasks)}
                    """;

                var chatMessages = new List<ChatMessage>
                {
                    new SystemChatMessage(systemPrompt),
                    new UserChatMessage(message)
                };

                var response = await _chatClient.CompleteChatAsync(chatMessages, cancellationToken: ct);
                var content = response.Value.Content[0].Text;

                _logger.LogInformation("OpenAI response: {Response}", content);

                // Clean up response (remove markdown code blocks if present)
                content = content.Trim();
                if (content.StartsWith("```json"))
                    content = content[7..];
                if (content.StartsWith("```"))
                    content = content[3..];
                if (content.EndsWith("```"))
                    content = content[..^3];
                content = content.Trim();

                var parsed = JsonSerializer.Deserialize<OpenAiParseResponse>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (parsed == null)
                {
                    throw new InvalidOperationException("Failed to parse OpenAI response");
                }

                return ConvertToResult(parsed);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error parsing message with OpenAI: {Message}", message);
                throw;
            }
        }

        private CalendarEntryParseResult ConvertToResult(OpenAiParseResponse response)
        {
            if (response.Type.Equals("meeting", StringComparison.OrdinalIgnoreCase))
            {
                // Meeting: always has a specific time and date
                var date = DateTime.Parse(response.Date ?? DateTime.Today.ToString("yyyy-MM-dd"));
                var time = TimeSpan.Parse(response.Time ?? "09:00");
                var startDateTime = date.Date + time;
                var endDateTime = startDateTime.AddHours(1);

                return new CalendarEntryParseResult
                {
                    Type = MessageType.Meeting,
                    Meeting = new CalendarMeeting(response.Title, startDateTime, endDateTime),
                    Task = null
                };
            }
            else
            {
                // Task: may or may not have a due date
                DateTimeOffset? dueDate = null;
                
                if (!string.IsNullOrEmpty(response.Date))
                {
                    // If date is specified, set to noon so Google Calendar shows it on the correct day
                    var date = DateTime.Parse(response.Date);
                    dueDate = date.Date.AddHours(12);
                }
                
                return new CalendarEntryParseResult
                {
                    Type = MessageType.Task,
                    Task = new CalendarTask(response.Title, dueDate, false),
                    Meeting = null
                };
            }
        }

        private class OpenAiParseResponse
        {
            [JsonPropertyName("type")]
            public string Type { get; set; } = string.Empty;

            [JsonPropertyName("title")]
            public string Title { get; set; } = string.Empty;

            [JsonPropertyName("date")]
            public string Date { get; set; } = string.Empty;

            [JsonPropertyName("time")]
            public string? Time { get; set; }
        }
    }
}
