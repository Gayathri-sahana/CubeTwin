using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRouteSupportToLoadingPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RouteId",
                table: "loading_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RouteStopName",
                table: "loading_plan_items",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RouteStopSequence",
                table: "loading_plan_items",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_loading_plans_RouteId",
                table: "loading_plans",
                column: "RouteId");

            migrationBuilder.AddForeignKey(
                name: "FK_loading_plans_routes_RouteId",
                table: "loading_plans",
                column: "RouteId",
                principalTable: "routes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_loading_plans_routes_RouteId",
                table: "loading_plans");

            migrationBuilder.DropIndex(
                name: "IX_loading_plans_RouteId",
                table: "loading_plans");

            migrationBuilder.DropColumn(
                name: "RouteId",
                table: "loading_plans");

            migrationBuilder.DropColumn(
                name: "RouteStopName",
                table: "loading_plan_items");

            migrationBuilder.DropColumn(
                name: "RouteStopSequence",
                table: "loading_plan_items");
        }
    }
}
