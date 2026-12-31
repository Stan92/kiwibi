using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Drawing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Une heure pour arriver, comme un message.
            migrationBuilder.Sql("""
                INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Warning") VALUES
                    ('drawing', 'Envoyer un dessin', 3600, true, '[{"code": "drawing", "name": "Dessin", "kind": 6, "required": true, "min": null, "max": null, "choices": [], "unit": null}, {"code": "caption", "name": "Légende", "kind": 0, "required": false, "min": null, "max": 60, "choices": [], "unit": null}]', NULL)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
