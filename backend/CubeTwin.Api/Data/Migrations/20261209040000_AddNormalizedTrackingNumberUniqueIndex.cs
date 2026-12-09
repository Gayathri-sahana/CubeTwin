using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNormalizedTrackingNumberUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Enforces case-insensitive, whitespace-trimmed tracking number uniqueness
            // atomically in PostgreSQL while preserving existing stored values and casing.
            migrationBuilder.Sql(@"
CREATE UNIQUE INDEX IF NOT EXISTS ""UX_parcels_TrackingNumber_Normalized""
ON parcels (LOWER(BTRIM(""TrackingNumber"")));
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP INDEX IF EXISTS ""UX_parcels_TrackingNumber_Normalized"";
");
        }
    }
}
