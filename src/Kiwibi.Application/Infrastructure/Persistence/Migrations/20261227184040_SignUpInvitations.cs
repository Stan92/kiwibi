using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SignUpInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SignUpInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Language = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    AccountName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operator = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    OperatorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ResendAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TriedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    Error = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SignUpInvitations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SignUpInvitations_At",
                table: "SignUpInvitations",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_SignUpInvitations_TokenHash",
                table: "SignUpInvitations",
                column: "TokenHash",
                unique: true);

            // L'administration dépose une invitation, en demande le renvoi ou l'annule ; Kiwibi fait le reste. Elle lit
            // tout, sauf l'empreinte du lien.
            migrationBuilder.Sql("""
                GRANT SELECT ("Id", "At", "Email", "Language", "AccountName", "Message", "OperatorId", "Operator", "OperatorName",
                              "ResendAt", "CancelledAt", "TriedAt", "SentAt", "ExpiresAt", "AcceptedAt", "AccountId", "Error")
                    ON "SignUpInvitations" TO kiwibi_admin;
                GRANT INSERT ("Id", "At", "Email", "Language", "AccountName", "Message", "OperatorId", "Operator", "OperatorName")
                    ON "SignUpInvitations" TO kiwibi_admin;
                GRANT UPDATE ("ResendAt", "CancelledAt") ON "SignUpInvitations" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""REVOKE ALL ON "SignUpInvitations" FROM kiwibi_admin;""");

            migrationBuilder.DropTable(
                name: "SignUpInvitations");
        }
    }
}
