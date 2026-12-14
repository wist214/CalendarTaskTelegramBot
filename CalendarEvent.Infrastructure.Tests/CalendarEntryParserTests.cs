using System.Globalization;
using CalendarEvent.Domain.Entities;
using CalendarEvent.Infrastructure.Calendar;

namespace CalendarEvent.Infrastructure.Tests
{
    [TestFixture]
    public class CalendarEntryParserTests
    {
        private CalendarEntryParser _parser;

        [SetUp]
        public void Setup()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            _parser = new CalendarEntryParser();
        }

        // ===== Helpers =====

        private static DateTimeOffset ToLocalDto(DateTime local)
            => new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));

        private static void AssertDateTimeOffsetLocal(DateTimeOffset actual, DateTime expectedLocal)
        {
            var expected = ToLocalDto(expectedLocal);
            Assert.That(actual.Year, Is.EqualTo(expected.Year), "Year mismatch");
            Assert.That(actual.Month, Is.EqualTo(expected.Month), "Month mismatch");
            Assert.That(actual.Day, Is.EqualTo(expected.Day), "Day mismatch");
            Assert.That(actual.Hour, Is.EqualTo(expected.Hour), "Hour mismatch");
            Assert.That(actual.Minute, Is.EqualTo(expected.Minute), "Minute mismatch");
        }

        private static DateTime NextWeekday(DateTime start, DayOfWeek dow)
        {
            int delta = ((int)dow - (int)start.DayOfWeek + 7) % 7;
            if (delta == 0) delta = 7;
            return start.Date.AddDays(delta);
        }

        // ===== Tests =====

        [Test]
        public async Task Parses_Date_ddMM_Time_HH_MM_Title()
        {
            var res = await _parser.ParseAsync("22.08 16:30 Рыба", CancellationToken.None);

            Assert.NotNull(res);
            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            Assert.NotNull(res.Meeting);

            var expected = new DateTime(DateTime.Today.Year, 8, 22, 16, 30, 0);
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
            Assert.That(res.Meeting.Title, Is.EqualTo("Рыба"));
        }

        [Test]
        public async Task Parses_Date_ddMM_Time_HourOnly_WithSpace_Title()
        {
            var res = await _parser.ParseAsync("22.08 16 Рыба", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            var expected = new DateTime(DateTime.Today.Year, 8, 22, 16, 0, 0);
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
            Assert.That(res.Meeting.Title, Is.EqualTo("Рыба"));
        }

        [Test]
        public async Task Parses_BareHour_NotPartOfDate()
        {
            var res = await _parser.ParseAsync("16 Рыба", CancellationToken.None);

            var expected = DateTime.Today.Date.AddHours(16);
            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
            Assert.That(res.Meeting.Title, Is.EqualTo("Рыба"));
        }

        [Test]
        public async Task DoesNotTreat_DayFromDate_AsTime()
        {
            var res = await _parser.ParseAsync("22.08 Рыба", CancellationToken.None);

            // Tasks now get 12:00 noon so Google Calendar shows them on the correct day
            var expected = new DateTime(DateTime.Today.Year, 8, 22, 12, 0, 0);
            Assert.That(res.Type, Is.EqualTo(MessageType.Task));
            AssertDateTimeOffsetLocal(res.Task!.Due.Value, expected);
            Assert.That(res.Task.Title, Is.EqualTo("Рыба"));
        }

        [Test]
        public async Task Date_ddMM_WithoutTime_Is_Task()
        {
            var res = await _parser.ParseAsync("22.08 Задача", CancellationToken.None);
            Assert.That(res.Type, Is.EqualTo(MessageType.Task));
            // Task should have 12:00 noon
            var expected = new DateTime(DateTime.Today.Year, 8, 22, 12, 0, 0);
            AssertDateTimeOffsetLocal(res.Task!.Due.Value, expected);
        }

        [Test]
        public async Task When_NoDateNoTime_Type_Is_Task_With_DefaultNoonToday()
        {
            var res = await _parser.ParseAsync("Сделать дело", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Task));
            Assert.NotNull(res.Task);
            Assert.That(res.Task!.Title, Is.EqualTo("Сделать дело"));

            // Tasks without date/time get today at 12:00 noon
            var expected = DateTime.Today.AddHours(12);
            AssertDateTimeOffsetLocal(res.Task.Due.Value, expected);
        }

        [Test]
        public async Task TimeWithColon_NotMistaken_For_Date()
        {
            var res = await _parser.ParseAsync("16:30 Рыба", CancellationToken.None);

            var expected = DateTime.Today.Date.AddHours(16).AddMinutes(30);
            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
            Assert.That(res.Meeting.Title, Is.EqualTo("Рыба"));
        }

        [Test]
        public async Task BareHour_NearDate_StillWorks_WhenNotOverlapping()
        {
            var res = await _parser.ParseAsync("22.08 16 Рыба большая", CancellationToken.None);

            var expected = new DateTime(DateTime.Today.Year, 8, 22, 16, 0, 0);
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
            Assert.That(res.Meeting.Title, Is.EqualTo("Рыба большая"));
        }

        [Test]
        public async Task Meeting_Has_OneHour_Duration()
        {
            var res = await _parser.ParseAsync("22.08 16:00 Встреча", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            var expectedStart = new DateTime(DateTime.Today.Year, 8, 22, 16, 0, 0);
            var expectedEnd = expectedStart.AddHours(1);
            
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expectedStart);
            AssertDateTimeOffsetLocal(res.Meeting.End, expectedEnd);
        }

        [Test]
        public async Task Task_Without_Time_Gets_Noon()
        {
            var res = await _parser.ParseAsync("Купить молоко", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Task));
            Assert.That(res.Task!.Due.HasValue, Is.True);
            
            // Should be today at 12:00 noon
            var expected = DateTime.Today.AddHours(12);
            AssertDateTimeOffsetLocal(res.Task.Due!.Value, expected);
        }

        [Test]
        public async Task TimeWithPrep_V_Creates_Meeting()
        {
            var res = await _parser.ParseAsync("в 15 Встреча", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            var expected = DateTime.Today.Date.AddHours(15);
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
        }

        [Test]
        public async Task TimeWithPrep_Na_Creates_Meeting()
        {
            var res = await _parser.ParseAsync("Данек на 15", CancellationToken.None);

            Assert.That(res.Type, Is.EqualTo(MessageType.Meeting));
            var expected = DateTime.Today.Date.AddHours(15);
            AssertDateTimeOffsetLocal(res.Meeting!.Start, expected);
        }
    }
}
