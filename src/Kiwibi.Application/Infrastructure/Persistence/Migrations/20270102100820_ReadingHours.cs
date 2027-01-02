using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChattyToldAt",
                table: "Sensors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ThinnedAt",
                table: "Sensors",
                type: "timestamp with time zone",
                nullable: true);

            // Écrit à la main : EF Core ne sait pas créer une table découpée (« partitionnée »). Les colonnes
            // sont celles de l'entité ReadingHour.
            migrationBuilder.Sql("""
                CREATE TABLE "ReadingHours" (
                    "DeviceId" character varying(20) NOT NULL,
                    "Hour" timestamp with time zone NOT NULL,
                    "AccountId" uuid NOT NULL,
                    "Late" integer NOT NULL,
                    "Skipped" integer NOT NULL,
                    CONSTRAINT "PK_ReadingHours" PRIMARY KEY ("DeviceId", "Hour"),
                    CONSTRAINT "FK_ReadingHours_Accounts_AccountId" FOREIGN KEY ("AccountId")
                        REFERENCES "Accounts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_ReadingHours_Devices_DeviceId" FOREIGN KEY ("DeviceId")
                        REFERENCES "Devices" ("Id") ON DELETE CASCADE
                ) PARTITION BY RANGE ("Hour");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ReadingHours_AccountId",
                table: "ReadingHours",
                column: "AccountId");

            // En dernier, pour que chaque mois reçoive les index. pg_partman crée les mois à l'avance et efface
            // les mois plus anciens que la durée de conservation, réglée au démarrage.
            migrationBuilder.Sql("""
                SELECT partman.create_parent(p_parent_table := 'public.ReadingHours', p_control := 'Hour', p_interval := '1 month', p_premake := 4);

                -- Ce que la porte se rappelle d'un capteur trop bavard. Elle n'y touche que par sa fonction.
                CREATE TABLE intake."ThinnedTopics" (
                    "SensorId" character varying(20) NOT NULL REFERENCES public."Sensors" ("Id") ON DELETE CASCADE,
                    "Topic" text NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    PRIMARY KEY ("SensorId", "Topic")
                );

                CREATE OR REPLACE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
                RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    today date := (received AT TIME ZONE 'UTC')::date;
                    found_sensor public."Sensors";
                    kept boolean;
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
                    kept := found_sensor."KeptCount" <= (CASE WHEN found_sensor."Home" THEN 500000 WHEN found_sensor."QualifiedAt" IS NULL THEN 1440 ELSE 20000 END)
                        AND found_sensor."KeptBytes" <= (CASE WHEN found_sensor."Home" THEN 419430400 WHEN found_sensor."QualifiedAt" IS NULL THEN 2097152 ELSE 41943040 END);
                    -- Au-delà de sa place d'une journée, un capteur en service garde un message par minute et par adresse. Le
                    -- nombre d'adresses est limité : il pourrait en inventer une par message.
                    IF NOT kept AND (found_sensor."Home" OR found_sensor."QualifiedAt" IS NOT NULL) THEN
                        IF found_sensor."ThinnedAt" IS NULL OR (found_sensor."ThinnedAt" AT TIME ZONE 'UTC')::date <> today THEN
                            DELETE FROM intake."ThinnedTopics" t WHERE t."SensorId" = sensor;
                            UPDATE public."Sensors" s SET "ThinnedAt" = received WHERE s."Id" = sensor;
                        END IF;
                        UPDATE intake."ThinnedTopics" t SET "At" = received WHERE t."SensorId" = sensor AND t."Topic" = left(topic, 500)
                            AND date_trunc('minute', t."At") <> date_trunc('minute', received);
                        kept := FOUND;
                        IF NOT kept AND (SELECT count(*) FROM intake."ThinnedTopics" t WHERE t."SensorId" = sensor) < (CASE WHEN found_sensor."Home" THEN 300 ELSE 20 END) THEN
                            INSERT INTO intake."ThinnedTopics" ("SensorId", "Topic", "At") VALUES (sensor, left(topic, 500), received) ON CONFLICT DO NOTHING;
                            kept := FOUND;
                        END IF;
                    END IF;
                    IF kept THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted", "Number")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false, found_sensor."MessageCount");
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                        -- Une maison n'est pas un appareil : rien à compter pour elle.
                        INSERT INTO public."ReadingHours" ("DeviceId", "Hour", "AccountId", "Late", "Skipped")
                            SELECT d."Id", date_trunc('hour', received, 'UTC'), d."AccountId", 0, 1 FROM public."Devices" d WHERE d."Id" = sensor AND d."Bought"
                            ON CONFLICT ("DeviceId", "Hour") DO UPDATE SET "Skipped" = public."ReadingHours"."Skipped" + 1;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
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
                    IF found_sensor."KeptCount" <= (CASE WHEN found_sensor."Home" THEN 500000 WHEN found_sensor."QualifiedAt" IS NULL THEN 1440 ELSE 20000 END)
                        AND found_sensor."KeptBytes" <= (CASE WHEN found_sensor."Home" THEN 419430400 WHEN found_sensor."QualifiedAt" IS NULL THEN 2097152 ELSE 41943040 END) THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted", "Number")
                        VALUES (gen_random_uuid(), received, found_sensor."AccountId", sensor, left(topic, 500), left(client, 200), payload, false, found_sensor."MessageCount");
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || sensor);
                    RETURN true;
                END
                $$;
                DROP TABLE intake."ThinnedTopics";
                DELETE FROM partman.part_config WHERE parent_table = 'public.ReadingHours';
                """);
            migrationBuilder.DropTable(
                name: "ReadingHours");

            migrationBuilder.DropColumn(
                name: "ChattyToldAt",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "ThinnedAt",
                table: "Sensors");
        }
    }
}
