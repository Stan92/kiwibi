using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotificationChoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NotificationChoices",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Topic = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Email = table.Column<bool>(type: "boolean", nullable: false),
                    Push = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationChoices", x => new { x.UserId, x.Topic });
                    table.ForeignKey(
                        name: "FK_NotificationChoices_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Qui avait coupé l'e-mail des alertes le garde coupé ; les notifications restaient permises.
            migrationBuilder.Sql("""
                INSERT INTO "NotificationChoices" ("UserId", "Topic", "Email", "Push")
                SELECT "UserId", 'alerts', false, true FROM "AlertPreferences" WHERE NOT "Email";
                """);

            migrationBuilder.DropColumn(
                name: "Email",
                table: "AlertPreferences");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Email",
                table: "AlertPreferences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql("""
                UPDATE "AlertPreferences" p SET "Email" = false
                FROM "NotificationChoices" c WHERE c."UserId" = p."UserId" AND c."Topic" = 'alerts' AND NOT c."Email";
                """);

            migrationBuilder.DropTable(
                name: "NotificationChoices");
        }
    }
}
