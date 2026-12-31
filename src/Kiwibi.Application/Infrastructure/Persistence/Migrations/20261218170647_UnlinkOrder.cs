using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnlinkOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Internal",
                table: "Orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // L'ordre que Kiwibi envoie lui-même avant de délier une carte : elle oublie son code de connexion.
            migrationBuilder.Sql("""
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning", "Internal") VALUES
                    ('unlink', 'Oublier Kiwibi', 30, false, '[]', NULL, true)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Internal",
                table: "Orders");
        }
    }
}
