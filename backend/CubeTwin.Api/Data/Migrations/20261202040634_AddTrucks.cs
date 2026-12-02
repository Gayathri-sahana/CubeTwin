using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTrucks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "trucks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TruckCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RegistrationNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TruckType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Length = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    Width = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    Height = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    MaxWeightCapacity = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trucks", x => x.Id);
                    table.UniqueConstraint("AK_trucks_TruckCode", x => x.TruckCode);
                    table.CheckConstraint("CK_trucks_Height_Positive", "\"Height\" > 0");
                    table.CheckConstraint("CK_trucks_Length_Positive", "\"Length\" > 0");
                    table.CheckConstraint("CK_trucks_MaxWeightCapacity_Positive", "\"MaxWeightCapacity\" > 0");
                    table.CheckConstraint("CK_trucks_Width_Positive", "\"Width\" > 0");
                });

            // Preserve existing assignments: the new foreign key needs every parcels."TruckId" to match a
            // truck, and the trucks table starts empty. For each truck code already used by a parcel,
            // add a clearly marked placeholder truck (status Maintenance, type 'Unspecified', registration
            // 'UNSET-<code>', 1 m dimensions) so no parcel loses its assignment. The code is copied
            // exactly (same casing), so the foreign key matches. Capacity = weight currently assigned,
            // at least 1 and at most the column maximum. Update these trucks through PUT /api/trucks/{id}.
            // Lengths: 'UNSET-' (6) + code (max 20) = 26, which fits the 30-character column.
            // If no parcel has a TruckId, this inserts nothing.
            migrationBuilder.Sql(@"
                INSERT INTO trucks (""Id"", ""TruckCode"", ""RegistrationNumber"", ""TruckType"",
                                    ""Length"", ""Width"", ""Height"", ""MaxWeightCapacity"", ""Status"")
                SELECT gen_random_uuid(), p.""TruckId"", 'UNSET-' || p.""TruckId"", 'Unspecified',
                       1, 1, 1, GREATEST(LEAST(SUM(p.""Weight""), 99999999.99), 1), 'Maintenance'
                FROM parcels p
                WHERE p.""TruckId"" IS NOT NULL
                GROUP BY p.""TruckId"";");

            migrationBuilder.CreateIndex(
                name: "IX_parcels_TruckId",
                table: "parcels",
                column: "TruckId");

            migrationBuilder.CreateIndex(
                name: "IX_trucks_RegistrationNumber",
                table: "trucks",
                column: "RegistrationNumber",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_parcels_trucks_TruckId",
                table: "parcels",
                column: "TruckId",
                principalTable: "trucks",
                principalColumn: "TruckCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_parcels_trucks_TruckId",
                table: "parcels");

            migrationBuilder.DropTable(
                name: "trucks");

            migrationBuilder.DropIndex(
                name: "IX_parcels_TruckId",
                table: "parcels");
        }
    }
}
