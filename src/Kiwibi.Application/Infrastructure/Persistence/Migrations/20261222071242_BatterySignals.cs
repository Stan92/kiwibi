using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BatterySignals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Vocabulaire commun des cartes à batterie : une carte qui ne se décrit pas a ainsi les bons noms et unités.
            migrationBuilder.Sql("""
                INSERT INTO "Signals" ("Code", "Kind", "Name", "Unit", "Decimals", "Min", "Max", "Alert") VALUES
                    ('battery', 'Measure', 'Batterie', '%', 0, 0, 100, false),
                    ('battery_voltage', 'Measure', 'Tension de la batterie', 'V', 2, 0, 60, false)
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "Signals" WHERE "Code" IN ('battery', 'battery_voltage');""");
        }
    }
}
