using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ProgressService.Infrastructure.Persistence;

#nullable disable

namespace ProgressService.Migrations
{
    /// <summary>
    /// Data-only migration. Workout logs written before CompletedAt was assigned hold
    /// 0001-01-01. The real completion time was never stored, so the closest recorded
    /// evidence is used: the user's last workout date from the Streaks table. Rows with no
    /// streak are left as they are. UserStatistics rows created without UpdatedAt get the
    /// migration time.
    /// </summary>
    [DbContext(typeof(ProgressDbContext))]
    [Migration("20261204120000_BackfillWorkoutLogCompletedAt")]
    public partial class BackfillWorkoutLogCompletedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE w
SET w.CompletedAt = s.LastWorkoutDate
FROM WorkoutLogs w
INNER JOIN Streaks s ON s.UserId = w.UserId
WHERE w.CompletedAt < '1900-01-01' AND s.LastWorkoutDate IS NOT NULL;

UPDATE UserStatistics
SET UpdatedAt = GETUTCDATE()
WHERE UpdatedAt < '1900-01-01';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversible: the original values carried no information.
        }
    }
}
