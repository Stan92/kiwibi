using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Sensors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Sensors",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    UserName = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PasswordHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    Suspended = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastMessageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    MessageCount = table.Column<long>(type: "bigint", nullable: false),
                    SkippedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    KeptDay = table.Column<DateOnly>(type: "date", nullable: true),
                    KeptCount = table.Column<int>(type: "integer", nullable: false),
                    KeptBytes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sensors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Sensors_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Sensors_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes sont celles
            // de l'entité SensorMessage.
            migrationBuilder.Sql("""
                CREATE TABLE "SensorMessages" (
                    "Id" uuid NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "SensorId" character varying(20) NOT NULL,
                    "Topic" character varying(500) NOT NULL,
                    "Client" character varying(200) NOT NULL,
                    "Payload" bytea NOT NULL,
                    "Pasted" boolean NOT NULL,
                    CONSTRAINT "PK_SensorMessages" PRIMARY KEY ("Id", "At"),
                    CONSTRAINT "FK_SensorMessages_Sensors_SensorId" FOREIGN KEY ("SensorId")
                        REFERENCES "Sensors" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("At");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_SensorMessages_SensorId_At",
                table: "SensorMessages",
                columns: new[] { "SensorId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Sensors_AccountId",
                table: "Sensors",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Sensors_PlaceId",
                table: "Sensors",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Sensors_UserName",
                table: "Sensors",
                column: "UserName",
                unique: true);

            // Après les index, pour que chaque jour les reçoive. pg_partman crée les jours à l'avance et efface ceux de plus
            // de 7 jours.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(
                    p_parent_table := 'public.SensorMessages', p_control := 'At',
                    p_interval := '1 day', p_premake := 4);
                """);

            // La porte des capteurs (Kiwibi.Intake) est ouverte sur Internet. Son rôle ne lit aucune table : une vue lui donne
            // les accès, et une fonction lui laisse déposer un message, rien d'autre. Commun à toutes les bases du serveur, le
            // rôle peut déjà exister ; sans mot de passe, il ne peut pas se connecter : Kiwibi.Cloud lui en donne un au
            // démarrage (Kiwibi:IntakeDatabasePassword).
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    CREATE ROLE kiwibi_intake NOLOGIN;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN
                    NULL;
                END
                $$;
                CREATE SCHEMA intake;

                CREATE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL;

                -- Faux : l'accès n'existe plus. Par capteur et par jour, 1 440 messages et 2 Mo sont gardés ; au-delà, le message
                -- est compté et noté comme passé.
                CREATE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
                RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    today date := (received AT TIME ZONE 'UTC')::date;
                    found_sensor public."Sensors";
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = sensor) THEN
                        RETURN false;
                    END IF;
                    UPDATE public."Sensors" s SET
                        "LastMessageAt" = received, "MessageCount" = s."MessageCount" + 1, "KeptDay" = today,
                        "KeptCount" = CASE WHEN s."KeptDay" = today THEN s."KeptCount" ELSE 0 END + 1,
                        "KeptBytes" = CASE WHEN s."KeptDay" = today THEN least(s."KeptBytes", 1000000000) ELSE 0 END + octet_length(payload)
                    WHERE s."Id" = sensor RETURNING * INTO found_sensor;
                    IF NOT FOUND THEN
                        RETURN false;
                    END IF;
                    IF found_sensor."KeptCount" <= 1440 AND found_sensor."KeptBytes" <= 2097152 THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false);
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;

                REVOKE ALL ON FUNCTION intake.keep_message(text, timestamptz, text, text, bytea) FROM PUBLIC;
                GRANT USAGE ON SCHEMA intake TO kiwibi_intake;
                GRANT SELECT ON intake."SensorAccess" TO kiwibi_intake;
                GRANT EXECUTE ON FUNCTION intake.keep_message(text, timestamptz, text, text, bytea) TO kiwibi_intake;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP SCHEMA intake CASCADE;
                DELETE FROM partman.part_config WHERE parent_table = 'public.SensorMessages';
                """);

            migrationBuilder.DropTable(
                name: "SensorMessages");

            migrationBuilder.DropTable(
                name: "Sensors");
        }
    }
}
