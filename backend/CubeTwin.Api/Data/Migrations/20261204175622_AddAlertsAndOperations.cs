using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertsAndOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AlertType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ParcelId = table.Column<Guid>(type: "uuid", nullable: true),
                    ParcelTrackingNumberSnapshot = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    TruckId = table.Column<Guid>(type: "uuid", nullable: true),
                    TruckCodeSnapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RouteId = table.Column<Guid>(type: "uuid", nullable: true),
                    RouteCodeSnapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RouteStopId = table.Column<Guid>(type: "uuid", nullable: true),
                    RouteStopNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AssignedToRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    AssignedToUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignedToDisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcknowledgedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AcknowledgedByRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResolvedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedByRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ResolutionNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DismissedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DismissedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DismissedByRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    DismissalReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    EscalationLevel = table.Column<int>(type: "integer", nullable: false),
                    LastEscalatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alerts_parcels_ParcelId",
                        column: x => x.ParcelId,
                        principalTable: "parcels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_alerts_route_stops_RouteStopId",
                        column: x => x.RouteStopId,
                        principalTable: "route_stops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_alerts_routes_RouteId",
                        column: x => x.RouteId,
                        principalTable: "routes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_alerts_trucks_TruckId",
                        column: x => x.TruckId,
                        principalTable: "trucks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "alert_activity_history",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ActorRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorDisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TargetRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_activity_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alert_activity_history_alerts_AlertId",
                        column: x => x.AlertId,
                        principalTable: "alerts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientRole = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    RecipientUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    IsRead = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_notifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alert_notifications_alerts_AlertId",
                        column: x => x.AlertId,
                        principalTable: "alerts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_role_recipients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_role_recipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alert_role_recipients_alerts_AlertId",
                        column: x => x.AlertId,
                        principalTable: "alerts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_alert_activity_history_AlertId_CreatedAt",
                table: "alert_activity_history",
                columns: new[] { "AlertId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_notifications_AlertId",
                table: "alert_notifications",
                column: "AlertId");

            migrationBuilder.CreateIndex(
                name: "IX_alert_notifications_RecipientRole_IsRead_CreatedAt",
                table: "alert_notifications",
                columns: new[] { "RecipientRole", "IsRead", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_role_recipients_AlertId_Role",
                table: "alert_role_recipients",
                columns: new[] { "AlertId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_alert_role_recipients_Role",
                table: "alert_role_recipients",
                column: "Role");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_AlertCode",
                table: "alerts",
                column: "AlertCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_alerts_Category",
                table: "alerts",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_DedupeKey_Active",
                table: "alerts",
                column: "DedupeKey",
                unique: true,
                filter: "\"DedupeKey\" IS NOT NULL AND \"Status\" IN ('New', 'Acknowledged', 'Assigned', 'InProgress')");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_ParcelId",
                table: "alerts",
                column: "ParcelId");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_RouteId",
                table: "alerts",
                column: "RouteId");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_RouteStopId",
                table: "alerts",
                column: "RouteStopId");

            migrationBuilder.CreateIndex(
                name: "IX_alerts_Status_Severity_CreatedAt",
                table: "alerts",
                columns: new[] { "Status", "Severity", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_alerts_TruckId",
                table: "alerts",
                column: "TruckId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert_activity_history");

            migrationBuilder.DropTable(
                name: "alert_notifications");

            migrationBuilder.DropTable(
                name: "alert_role_recipients");

            migrationBuilder.DropTable(
                name: "alerts");
        }
    }
}
