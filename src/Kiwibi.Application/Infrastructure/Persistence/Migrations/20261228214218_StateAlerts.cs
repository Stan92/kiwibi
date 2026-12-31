using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StateAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Alerts_RuleId_DeviceId",
                table: "Alerts");

            migrationBuilder.AddColumn<string>(
                name: "Element",
                table: "Alerts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ElementName",
                table: "Alerts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Unsure",
                table: "Alerts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Element",
                table: "AlertRules",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "AlertRules",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_RuleId_DeviceId_Element",
                table: "Alerts",
                columns: new[] { "RuleId", "DeviceId", "Element" },
                unique: true,
                filter: "\"ClosedAt\" IS NULL")
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Alerts_RuleId_DeviceId_Element",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Element",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "ElementName",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Unsure",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Element",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "State",
                table: "AlertRules");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_RuleId_DeviceId",
                table: "Alerts",
                columns: new[] { "RuleId", "DeviceId" },
                unique: true,
                filter: "\"ClosedAt\" IS NULL");
        }
    }
}
