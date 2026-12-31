using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Admin.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountNotes",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Pinned = table.Column<bool>(type: "boolean", nullable: false),
                    RemindOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Done = table.Column<bool>(type: "boolean", nullable: false),
                    RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountNotes_Operators_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "admin",
                        principalTable: "Operators",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountNotes_AccountId_CreatedAt",
                schema: "admin",
                table: "AccountNotes",
                columns: new[] { "AccountId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountNotes_AuthorId",
                schema: "admin",
                table: "AccountNotes",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountNotes_Pinned",
                schema: "admin",
                table: "AccountNotes",
                column: "AccountId",
                unique: true,
                filter: "\"Pinned\"");

            migrationBuilder.CreateIndex(
                name: "IX_AccountNotes_RemindOn",
                schema: "admin",
                table: "AccountNotes",
                column: "RemindOn",
                filter: "\"Kind\" = 'Todo' AND NOT \"Done\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountNotes",
                schema: "admin");
        }
    }
}
