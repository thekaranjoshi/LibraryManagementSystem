using LibraryManagementSystem.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LibraryManagementSystem.Data
{
    /// <summary>
    /// Start-up steps used when the app is hosted. All of them are off unless switched on
    /// by configuration, so local development behaves as before.
    /// </summary>
    public static class HostingSetup
    {
        /// <summary>Accepts both Npgsql "Host=..." strings and postgresql:// URLs.</summary>
        public static string ToNpgsql(string connectionString)
        {
            if (!connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
                && !connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            {
                return connectionString;
            }

            var uri = new Uri(connectionString);
            var credentials = uri.UserInfo.Split(':', 2);
            return new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = uri.AbsolutePath.TrimStart('/'),
                Username = Uri.UnescapeDataString(credentials[0]),
                Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : string.Empty,
                SslMode = uri.Query.Contains("sslmode=disable") ? SslMode.Disable : SslMode.Require,
            }.ConnectionString;
        }

        public static async Task PrepareDatabaseAsync(this WebApplication app)
        {
            // WARNING: Demo:ResetOnStart deletes everything in the database. Use it only
            // for a throwaway demo database.
            var reset = app.Configuration.GetValue<bool>("Demo:ResetOnStart");
            if (!reset && !app.Configuration.GetValue<bool>("Database:MigrateOnStart"))
            {
                return;
            }

            await PrepareAsync(app.Services, reset);
        }

        /// <summary>Migrates the database, first emptying it and adding sample data if asked.</summary>
        public static async Task PrepareAsync(IServiceProvider services, bool reset)
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LibraryDbContext>();

            if (reset)
            {
                await db.Database.ExecuteSqlRawAsync("DROP SCHEMA IF EXISTS public CASCADE; CREATE SCHEMA public;");
            }

            await db.Database.MigrateAsync();

            // The citext type may have just been (re)created.
            // Opened through EF, which copes with a connection the migration left open.
            await db.Database.OpenConnectionAsync();
            await ((NpgsqlConnection)db.Database.GetDbConnection()).ReloadTypesAsync();
            await db.Database.CloseConnectionAsync();

            if (reset)
            {
                await AddDemoActivityAsync(db);

                // Pooled connections still hold details of the tables that were just dropped.
                NpgsqlConnection.ClearAllPools();
            }
        }

        /// <summary>Invented members, plans and loans so the demo is not empty.</summary>
        private static async Task AddDemoActivityAsync(LibraryDbContext db)
        {
            db.Members.AddRange(
                new Member { FullName = "Kavya Rao", Email = "kavya@example.com", Phone = "9000000003", IsActive = true },
                new Member { FullName = "Dev Trivedi", Email = "dev@example.com", Phone = "9000000004", IsActive = true },
                new Member { FullName = "Isha Pandya", Email = "isha@example.com", Phone = "9000000005", IsActive = true });
            await db.SaveChangesAsync();

            var today = DateOnly.FromDateTime(DateTime.Today);
            var members = await db.Members.OrderBy(m => m.MemberId).ToListAsync();
            var books = await db.Books.OrderBy(b => b.BookId).ToListAsync();
            var plans = await db.MembershipTypes.OrderBy(t => t.MembershipTypeId).ToListAsync();

            for (var i = 0; i < members.Count; i++)
            {
                db.Memberships.Add(new Membership
                {
                    MemberId = members[i].MemberId,
                    MembershipTypeId = plans[i % plans.Count].MembershipTypeId,
                    StartDate = today.AddDays(-60),
                    EndDate = today.AddDays(300),
                    PaymentStatus = "Paid",
                    Status = "Active",
                });
            }

            // Two books on loan and one overdue.
            var loans = new[] { (Issued: -6, Due: 8), (Issued: -3, Due: 11), (Issued: -30, Due: -9) };
            for (var i = 0; i < loans.Length && i < books.Count && i < members.Count; i++)
            {
                db.Loans.Add(new Loan
                {
                    BookId = books[i].BookId,
                    MemberId = members[i].MemberId,
                    IssueDate = today.AddDays(loans[i].Issued),
                    DueDate = today.AddDays(loans[i].Due),
                });
            }

            await db.SaveChangesAsync();
        }
    }
}
