using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadingPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "loading_plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TruckId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    ParcelCount = table.Column<int>(type: "integer", nullable: false),
                    UnplacedCount = table.Column<int>(type: "integer", nullable: false),
                    TotalWeightKg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    MaxWeightCapacityKg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    UsedVolumeM3 = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    TruckVolumeM3 = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    VolumeUtilizationPct = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    WeightUtilizationPct = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loading_plans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_loading_plans_trucks_TruckId",
                        column: x => x.TruckId,
                        principalTable: "trucks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "loading_plan_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LoadingPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParcelId = table.Column<Guid>(type: "uuid", nullable: false),
                    LoadingSequence = table.Column<int>(type: "integer", nullable: false),
                    IsPlaced = table.Column<bool>(type: "boolean", nullable: false),
                    UnplacedReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PositionXMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    PositionYMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    PositionZMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    OrientedLengthMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    OrientedWidthMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    OrientedHeightMm = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    RotationYawDeg = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loading_plan_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_loading_plan_items_loading_plans_LoadingPlanId",
                        column: x => x.LoadingPlanId,
                        principalTable: "loading_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_loading_plan_items_parcels_ParcelId",
                        column: x => x.ParcelId,
                        principalTable: "parcels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_loading_plan_items_LoadingPlanId_ParcelId",
                table: "loading_plan_items",
                columns: new[] { "LoadingPlanId", "ParcelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_loading_plan_items_ParcelId",
                table: "loading_plan_items",
                column: "ParcelId");

            migrationBuilder.CreateIndex(
                name: "IX_loading_plans_PlanCode",
                table: "loading_plans",
                column: "PlanCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_loading_plans_TruckId",
                table: "loading_plans",
                column: "TruckId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "loading_plan_items");

            migrationBuilder.DropTable(
                name: "loading_plans");
        }
    }
}
