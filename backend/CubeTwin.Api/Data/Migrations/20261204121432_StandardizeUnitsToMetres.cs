using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class StandardizeUnitsToMetres : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Widen parcel dimension precision BEFORE converting cm -> m so 44.01 cm -> 0.4401 m is lossless.
            migrationBuilder.AlterColumn<decimal>(
                name: "Width",
                table: "parcels",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(8,2)",
                oldPrecision: 8,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "Length",
                table: "parcels",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(8,2)",
                oldPrecision: 8,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "Height",
                table: "parcels",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(8,2)",
                oldPrecision: 8,
                oldScale: 2);

            // 2. Convert existing parcel dimensions from centimetres (cm) to metres (m).
            migrationBuilder.Sql(@"
                UPDATE parcels
                SET ""Length"" = ROUND(""Length"" / 100.0, 4),
                    ""Width""  = ROUND(""Width""  / 100.0, 4),
                    ""Height"" = ROUND(""Height"" / 100.0, 4);");

            // 3. Preserve any existing loading_plan_items rows by renaming and converting mm -> m.
            migrationBuilder.RenameColumn(name: "PositionXMm", table: "loading_plan_items", newName: "PositionXM");
            migrationBuilder.RenameColumn(name: "PositionYMm", table: "loading_plan_items", newName: "PositionYM");
            migrationBuilder.RenameColumn(name: "PositionZMm", table: "loading_plan_items", newName: "PositionZM");
            migrationBuilder.RenameColumn(name: "OrientedLengthMm", table: "loading_plan_items", newName: "OrientedLengthM");
            migrationBuilder.RenameColumn(name: "OrientedWidthMm", table: "loading_plan_items", newName: "OrientedWidthM");
            migrationBuilder.RenameColumn(name: "OrientedHeightMm", table: "loading_plan_items", newName: "OrientedHeightM");

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionXM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionYM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionZM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedLengthM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedWidthM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedHeightM",
                table: "loading_plan_items",
                type: "numeric(12,5)",
                precision: 12,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2);

            migrationBuilder.Sql(@"
                UPDATE loading_plan_items
                SET ""PositionXM""      = ROUND(""PositionXM""      / 1000.0, 5),
                    ""PositionYM""      = ROUND(""PositionYM""      / 1000.0, 5),
                    ""PositionZM""      = ROUND(""PositionZM""      / 1000.0, 5),
                    ""OrientedLengthM"" = ROUND(""OrientedLengthM"" / 1000.0, 5),
                    ""OrientedWidthM""  = ROUND(""OrientedWidthM""  / 1000.0, 5),
                    ""OrientedHeightM"" = ROUND(""OrientedHeightM"" / 1000.0, 5);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Reverse m -> cm on parcels BEFORE narrowing numeric(10,4) -> numeric(8,2).
            migrationBuilder.Sql(@"
                UPDATE parcels
                SET ""Length"" = ROUND(""Length"" * 100.0, 2),
                    ""Width""  = ROUND(""Width""  * 100.0, 2),
                    ""Height"" = ROUND(""Height"" * 100.0, 2);");

            migrationBuilder.AlterColumn<decimal>(
                name: "Width",
                table: "parcels",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "Length",
                table: "parcels",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "Height",
                table: "parcels",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            // Reverse m -> mm on loading_plan_items BEFORE narrowing and renaming back.
            migrationBuilder.Sql(@"
                UPDATE loading_plan_items
                SET ""PositionXM""      = ROUND(""PositionXM""      * 1000.0, 2),
                    ""PositionYM""      = ROUND(""PositionYM""      * 1000.0, 2),
                    ""PositionZM""      = ROUND(""PositionZM""      * 1000.0, 2),
                    ""OrientedLengthM"" = ROUND(""OrientedLengthM"" * 1000.0, 2),
                    ""OrientedWidthM""  = ROUND(""OrientedWidthM""  * 1000.0, 2),
                    ""OrientedHeightM"" = ROUND(""OrientedHeightM"" * 1000.0, 2);");

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionXM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionYM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "PositionZM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedLengthM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedWidthM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "OrientedHeightM",
                table: "loading_plan_items",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.RenameColumn(name: "PositionXM", table: "loading_plan_items", newName: "PositionXMm");
            migrationBuilder.RenameColumn(name: "PositionYM", table: "loading_plan_items", newName: "PositionYMm");
            migrationBuilder.RenameColumn(name: "PositionZM", table: "loading_plan_items", newName: "PositionZMm");
            migrationBuilder.RenameColumn(name: "OrientedLengthM", table: "loading_plan_items", newName: "OrientedLengthMm");
            migrationBuilder.RenameColumn(name: "OrientedWidthM", table: "loading_plan_items", newName: "OrientedWidthMm");
            migrationBuilder.RenameColumn(name: "OrientedHeightM", table: "loading_plan_items", newName: "OrientedHeightMm");
        }
    }
}
