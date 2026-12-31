using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Admin.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HelpTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HelpMails",
                schema: "admin",
                table: "Operators",
                type: "boolean",
                nullable: false,
                defaultValue: true);   // les collaborateurs déjà là reçoivent les e-mails, comme les nouveaux

            migrationBuilder.CreateTable(
                name: "HelpAssignments",
                schema: "admin",
                columns: table => new
                {
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpAssignments", x => x.ThreadId);
                    table.ForeignKey(
                        name: "FK_HelpAssignments_Operators_OperatorId",
                        column: x => x.OperatorId,
                        principalSchema: "admin",
                        principalTable: "Operators",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HelpAssignments_OperatorId",
                schema: "admin",
                table: "HelpAssignments",
                column: "OperatorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HelpAssignments",
                schema: "admin");

            migrationBuilder.DropColumn(
                name: "HelpMails",
                schema: "admin",
                table: "Operators");
        }
    }
}
