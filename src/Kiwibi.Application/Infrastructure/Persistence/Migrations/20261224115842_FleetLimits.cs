using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FleetLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FleetLimits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    CutsPerDay = table.Column<int>(type: "integer", nullable: false),
                    CutsPerWeek = table.Column<int>(type: "integer", nullable: false),
                    OnlinePercent = table.Column<int>(type: "integer", nullable: false),
                    AbsentHours = table.Column<int>(type: "integer", nullable: false),
                    BatteryPercent = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FleetLimits", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "FleetLimits",
                columns: new[] { "Id", "AbsentHours", "BatteryPercent", "CutsPerDay", "CutsPerWeek", "OnlinePercent" },
                values: new object[] { 1, 24, 20, 5, 10, 90 });

            // L'administration lit les seuils et ne change que leurs valeurs.
            migrationBuilder.Sql("""
                GRANT SELECT ON "FleetLimits" TO kiwibi_admin;
                GRANT UPDATE ("CutsPerDay", "CutsPerWeek", "OnlinePercent", "AbsentHours", "BatteryPercent") ON "FleetLimits" TO kiwibi_admin;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FleetLimits");
        }
    }
}
