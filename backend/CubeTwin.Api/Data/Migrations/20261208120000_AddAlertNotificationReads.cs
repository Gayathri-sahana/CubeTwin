using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CubeTwin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertNotificationReads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_notification_reads",
                columns: table => new
                {
                    AlertNotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_notification_reads", x => new { x.AlertNotificationId, x.UserId });
                    table.ForeignKey(
                        name: "FK_alert_notification_reads_alert_notifications_AlertNotificat~",
                        column: x => x.AlertNotificationId,
                        principalTable: "alert_notifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_alert_notification_reads_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_alert_notification_reads_UserId",
                table: "alert_notification_reads",
                column: "UserId");

            // Backfill 1: Existing user-specific notifications marked read where RecipientUserId matches an existing user.
            migrationBuilder.Sql(@"
INSERT INTO alert_notification_reads (""AlertNotificationId"", ""UserId"", ""ReadAt"")
SELECT n.""Id"", n.""RecipientUserId"", COALESCE(n.""ReadAt"", n.""CreatedAt"", NOW())
FROM alert_notifications n
INNER JOIN users u ON u.""Id"" = n.""RecipientUserId""
WHERE n.""IsRead"" = true
  AND n.""RecipientUserId"" IS NOT NULL
ON CONFLICT (""AlertNotificationId"", ""UserId"") DO NOTHING;
");

            // Backfill 2: Existing role-wide notifications marked read for currently active users whose
            // (AppRole, OperationsDesignation) maps exactly to RecipientRole per LoginRoleMapper.ToUserRole.
            // Legacy Dispatcher and ManagementViewer notifications have no login role mapping and are not backfilled.
            migrationBuilder.Sql(@"
INSERT INTO alert_notification_reads (""AlertNotificationId"", ""UserId"", ""ReadAt"")
SELECT n.""Id"", u.""Id"", COALESCE(n.""ReadAt"", n.""CreatedAt"", NOW())
FROM alert_notifications n
INNER JOIN user_roles ur ON true
INNER JOIN roles r ON r.""Id"" = ur.""RoleId""
INNER JOIN users u ON u.""Id"" = ur.""UserId"" AND u.""IsActive"" = true
WHERE n.""IsRead"" = true
  AND n.""RecipientUserId"" IS NULL
  AND (
    (r.""NormalizedName"" = 'ADMINISTRATOR'   AND u.""OperationsDesignation"" IS NULL        AND n.""RecipientRole"" = 'SystemAdministrator') OR
    (r.""NormalizedName"" = 'OPERATIONSSTAFF' AND u.""OperationsDesignation"" = 'Supervisor' AND n.""RecipientRole"" = 'OperationsSupervisor') OR
    (r.""NormalizedName"" = 'OPERATIONSSTAFF' AND u.""OperationsDesignation"" = 'Operator'   AND n.""RecipientRole"" = 'WarehouseOperator') OR
    (r.""NormalizedName"" = 'DRIVER'          AND u.""OperationsDesignation"" IS NULL        AND n.""RecipientRole"" = 'DeliveryDriver')
  )
ON CONFLICT (""AlertNotificationId"", ""UserId"") DO NOTHING;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert_notification_reads");
        }
    }
}
