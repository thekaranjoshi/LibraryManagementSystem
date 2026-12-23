using LibraryManagementSystem.Data;

namespace LibraryManagementSystem.Tests
{
    public class DailyDemoResetTests
    {
        private static readonly TimeOnly ResetAt = new(21, 30);

        [Fact]
        public void Waits_until_later_the_same_day()
        {
            var now = new DateTime(2026, 1, 10, 20, 0, 0, DateTimeKind.Utc);

            Assert.Equal(TimeSpan.FromMinutes(90), DailyDemoReset.DelayUntil(ResetAt, now));
        }

        [Theory]
        [InlineData(21, 30, 24 * 60)]
        [InlineData(22, 30, 23 * 60)]
        public void Waits_until_the_next_day_once_the_time_has_passed(int hour, int minute, int expectedMinutes)
        {
            var now = new DateTime(2026, 1, 10, hour, minute, 0, DateTimeKind.Utc);

            Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), DailyDemoReset.DelayUntil(ResetAt, now));
        }
    }
}
