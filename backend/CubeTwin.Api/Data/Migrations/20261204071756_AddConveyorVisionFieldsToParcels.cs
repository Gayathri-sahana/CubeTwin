using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddConveyorVisionFieldsToParcels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "parcels",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ConfidenceScore",
                table: "parcels",
                type: "numeric(5,4)",
                precision: 5,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "parcels",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "NOW()");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "parcels",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetectionMetadataJson",
                table: "parcels",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageReference",
                table: "parcels",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MeasurementStatus",
                table: "parcels",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "MANUAL");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "parcels",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RegistrationMethod",
                table: "parcels",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "MANUAL");

            migrationBuilder.AddColumn<string>(
                name: "SecondaryImageReference",
                table: "parcels",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "parcels",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "NOW()");

            migrationBuilder.AddColumn<decimal>(
                name: "VolumeCm3",
                table: "parcels",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "VolumeM3",
                table: "parcels",
                type: "numeric(12,6)",
                precision: 12,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            // Backfill volumes for existing parcels stored in centimetres (cm),
            // leaving incomplete or non-positive records at 0 without altering dimensions.
            migrationBuilder.Sql(@"
                UPDATE parcels
                SET ""VolumeCm3"" = ROUND(""Length"" * ""Width"" * ""Height"", 2),
                    ""VolumeM3"" = ROUND((""Length"" * ""Width"" * ""Height"") / 1000000.0, 6)
                WHERE ""Length"" IS NOT NULL
                  AND ""Width"" IS NOT NULL
                  AND ""Height"" IS NOT NULL
                  AND ""Length"" > 0
                  AND ""Width"" > 0
                  AND ""Height"" > 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "ConfidenceScore",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "DetectionMetadataJson",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "ImageReference",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "MeasurementStatus",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "RegistrationMethod",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "SecondaryImageReference",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "VolumeCm3",
                table: "parcels");

            migrationBuilder.DropColumn(
                name: "VolumeM3",
                table: "parcels");
        }
    }
}
