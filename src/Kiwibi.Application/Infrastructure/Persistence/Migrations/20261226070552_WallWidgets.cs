using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Les écrans muraux passent aux widgets. Chaque écran garde ce qu'il montrait : l'heure, la météo si elle était
    /// montrée, « À voir », ses boutons, puis un widget par lieu (ou par appareil choisi).
    /// </summary>
    public partial class WallWidgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Widgets",
                table: "WallScreens",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.Sql("""
                UPDATE "WallScreens" w SET "Widgets" = (
                    SELECT coalesce(jsonb_agg(t.x ORDER BY t.o), '[]'::jsonb) FROM (
                        SELECT 1 AS o, jsonb_build_object('kind', 'clock', 'size', 2) AS x
                        UNION ALL SELECT 2, jsonb_build_object('kind', 'weather', 'size', 1) WHERE w."Weather"
                        UNION ALL SELECT 3, jsonb_build_object('kind', 'troubles', 'size', 1)
                        UNION ALL SELECT 10 + b.n, jsonb_strip_nulls(jsonb_build_object(
                                'kind', 'button', 'size', 1, 'deviceId', b.v->>'deviceId', 'type', b.v->>'type', 'element', b.v->>'element'))
                            FROM jsonb_array_elements(w."Buttons") WITH ORDINALITY AS b(v, n) WHERE w."Commands"
                        UNION ALL SELECT 100 + p.n, jsonb_build_object('kind', 'place', 'size', 4, 'placeId', p.id)
                            FROM unnest(w."PlaceIds") WITH ORDINALITY AS p(id, n) WHERE cardinality(w."DeviceIds") = 0
                        UNION ALL SELECT 100 + d.n, jsonb_build_object('kind', 'device', 'size', 1, 'deviceId', d.id)
                            FROM unnest(w."DeviceIds") WITH ORDINALITY AS d(id, n)
                    ) t);
                """);

            migrationBuilder.DropColumn(name: "Buttons", table: "WallScreens");
            migrationBuilder.DropColumn(name: "DeviceIds", table: "WallScreens");
            migrationBuilder.DropColumn(name: "Weather", table: "WallScreens");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "Buttons", table: "WallScreens", type: "jsonb", nullable: false, defaultValue: "[]");
            migrationBuilder.AddColumn<string[]>(name: "DeviceIds", table: "WallScreens", type: "text[]", nullable: false, defaultValue: new string[0]);
            migrationBuilder.AddColumn<bool>(name: "Weather", table: "WallScreens", type: "boolean", nullable: false, defaultValue: false);

            // Les widgets sans équivalent (courbe, photo, grande valeur) se perdent ; un lieu entier redevient « tous ».
            migrationBuilder.Sql("""
                UPDATE "WallScreens" w SET
                    "Weather" = EXISTS (SELECT 1 FROM jsonb_array_elements(w."Widgets") x WHERE x->>'kind' = 'weather'),
                    "Buttons" = coalesce((SELECT jsonb_agg(jsonb_strip_nulls(jsonb_build_object(
                            'deviceId', x->>'deviceId', 'type', x->>'type', 'element', x->>'element')) ORDER BY n)
                        FROM jsonb_array_elements(w."Widgets") WITH ORDINALITY AS e(x, n) WHERE x->>'kind' = 'button'), '[]'::jsonb),
                    "DeviceIds" = CASE WHEN EXISTS (SELECT 1 FROM jsonb_array_elements(w."Widgets") x WHERE x->>'kind' = 'place') THEN '{}'
                        ELSE coalesce((SELECT array_agg(DISTINCT x->>'deviceId') FROM jsonb_array_elements(w."Widgets") x
                            WHERE x->>'kind' IN ('device', 'value', 'chart', 'photo')), '{}') END;
                """);

            migrationBuilder.DropColumn(name: "Widgets", table: "WallScreens");
        }
    }
}
