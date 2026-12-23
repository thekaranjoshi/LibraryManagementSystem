using System.Globalization;

namespace LibraryManagementSystem.Data
{
    /// <summary>
    /// Puts the sample data back once a day, for a public demo that stays running.
    /// Registered only when Demo:ResetOnStart is true, because it deletes everything.
    /// </summary>
    public sealed class DailyDemoReset : BackgroundService
    {
        private readonly IServiceProvider _services;
        private readonly ILogger<DailyDemoReset> _log;
        private readonly TimeOnly _resetAtUtc;

        public DailyDemoReset(IServiceProvider services, IConfiguration configuration, ILogger<DailyDemoReset> log)
        {
            _services = services;
            _log = log;
            // 21:30 UTC is 03:00 in India.
            _resetAtUtc = TimeOnly.Parse(configuration["Demo:DailyResetUtc"] ?? "21:30", CultureInfo.InvariantCulture);
        }

        public static TimeSpan DelayUntil(TimeOnly timeUtc, DateTime nowUtc)
        {
            var next = nowUtc.Date + timeUtc.ToTimeSpan();
            return (next > nowUtc ? next : next.AddDays(1)) - nowUtc;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(DelayUntil(_resetAtUtc, DateTime.UtcNow), stoppingToken);
                try
                {
                    await HostingSetup.PrepareAsync(_services, reset: true);
                    _log.LogInformation("Demo data was reset.");
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "The daily demo reset failed.");
                }
            }
        }
    }
}
