using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NoticingAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "Before",
                table: "Alerts",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OutageId",
                table: "Alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Urgent",
                table: "AlertRules",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "UrgentAnytime",
                table: "AlertPreferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "Outages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    BackAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Devices = table.Column<List<string>>(type: "text[]", nullable: false),
                    Total = table.Column<int>(type: "integer", nullable: false),
                    Shared = table.Column<bool>(type: "boolean", nullable: false),
                    Cause = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AlertId = table.Column<Guid>(type: "uuid", nullable: true),
                    BackAlertId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Outages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Outages_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Outages_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_OutageId",
                table: "Alerts",
                column: "OutageId");

            migrationBuilder.CreateIndex(
                name: "IX_Outages_AccountId",
                table: "Outages",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Outages_PlaceId",
                table: "Outages",
                column: "PlaceId",
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_Outages_OutageId",
                table: "Alerts",
                column: "OutageId",
                principalTable: "Outages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_Outages_OutageId",
                table: "Alerts");

            migrationBuilder.DropTable(
                name: "Outages");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_OutageId",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Before",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "OutageId",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Urgent",
                table: "AlertRules");

            migrationBuilder.DropColumn(
                name: "UrgentAnytime",
                table: "AlertPreferences");
        }
    }
}
