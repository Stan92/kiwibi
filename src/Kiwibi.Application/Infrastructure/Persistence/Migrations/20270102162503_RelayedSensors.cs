using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kiwibi.Application.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RelayedSensors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Relay",
                table: "Sensors",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Serial",
                table: "Sensors",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceId",
                table: "Sensors",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StatesAt",
                table: "Sensors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MeasuredAt",
                table: "SensorMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sensors_SourceId_Serial",
                table: "Sensors",
                columns: new[] { "SourceId", "Serial" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Sensors_Sensors_SourceId",
                table: "Sensors",
                column: "SourceId",
                principalTable: "Sensors",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Écrit à la main. Un capteur derrière un serveur LoRaWAN n'a pas d'accès à lui : la vue l'écarte.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home", s."Home" OR s."Commanded" AS "Commanded", s."Relay"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL AND s."Serial" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);

                -- Les numéros d'envoi déjà reçus : un message renvoyé ne compte qu'une fois. Découpée par jour, gardée 7 jours.
                CREATE TABLE intake."SentNumbers" (
                    "SensorId" character varying(20) NOT NULL REFERENCES public."Sensors" ("Id") ON DELETE CASCADE,
                    "SendNumber" text NOT NULL,
                    "At" timestamp with time zone NOT NULL,
                    PRIMARY KEY ("SensorId", "SendNumber", "At")
                ) PARTITION BY RANGE ("At");
                SELECT partman.create_parent(p_parent_table := 'intake.SentNumbers', p_control := 'At', p_interval := '1 day', p_premake := 4);
                UPDATE partman.part_config SET retention = '7 days', retention_keep_table = false WHERE parent_table = 'intake.SentNumbers';

                -- Range un message, et dit ce qu'il est devenu : kept, already, ignored, full ou gone.
                CREATE FUNCTION intake.keep(sensor text, received timestamptz, client text, topic text, payload bytea,
                    measured timestamptz, send_number text, serial text, given_name text)
                RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    today date := (received AT TIME ZONE 'UTC')::date;
                    source public."Sensors";
                    found_sensor public."Sensors";
                    target text := sensor;
                    kept boolean;
                BEGIN
                    -- Cette ligne sert de verrou : le même message reçu deux fois en même temps n'est rangé qu'une fois.
                    SELECT * INTO source FROM public."Sensors" s WHERE s."Id" = sensor FOR UPDATE;
                    IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM intake."SensorAccess" a WHERE a."Id" = sensor) THEN
                        RETURN 'gone';
                    END IF;

                    IF source."Relay" THEN
                        UPDATE public."Sensors" s SET "LastMessageAt" = received, "MessageCount" = s."MessageCount" + 1 WHERE s."Id" = sensor;
                        PERFORM pg_notify('kiwibi_sensor_messages', source."AccountId" || '/' || source."PlaceId" || '/' || sensor);
                        IF serial IS NULL THEN
                            RETURN 'ignored';
                        END IF;
                        SELECT s."Id" INTO target FROM public."Sensors" s WHERE s."SourceId" = sensor AND s."Serial" = serial;
                        IF NOT FOUND THEN
                            -- Resté seul après la suppression de son serveur : il continue avec celui-ci, dans le même lieu.
                            UPDATE public."Sensors" s SET "SourceId" = sensor WHERE s."Id" = (
                                SELECT o."Id" FROM public."Sensors" o WHERE o."SourceId" IS NULL AND o."Serial" = serial
                                    AND o."AccountId" = source."AccountId" AND o."PlaceId" = source."PlaceId" ORDER BY o."LastMessageAt" DESC NULLS LAST LIMIT 1)
                            RETURNING s."Id" INTO target;
                        END IF;
                        IF target IS NULL THEN
                            IF (SELECT count(*) FROM public."Sensors" s WHERE s."SourceId" = sensor) >= 500 THEN
                                UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = sensor;
                                RETURN 'full';
                            END IF;
                            -- Le même alphabet que DeviceId, dans Kiwibi.Core.
                            SELECT string_agg(substr('23456789abcdefghjkmnpqrstuvwxyz', 1 + floor(random() * 31)::int, 1), '') INTO target FROM generate_series(1, 12);
                            INSERT INTO public."Sensors" ("Id", "AccountId", "PlaceId", "Name", "UserName", "PasswordHash", "SourceId", "Serial", "CreatedAt",
                                "Home", "Relay", "Commanded", "Suspended", "MessageCount", "KeptCount", "KeptBytes", "QualifiedCount", "ReadCount", "UsualMinutes")
                            VALUES (target, source."AccountId", source."PlaceId", left(coalesce(given_name, serial), 60), target, ''::bytea, sensor, serial, received,
                                false, false, false, false, 0, 0, 0, 0, 0, source."UsualMinutes");
                        ELSIF EXISTS (SELECT 1 FROM public."Sensors" s WHERE s."Id" = target AND s."Suspended")
                            OR EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = target AND d."DeletedAt" IS NOT NULL) THEN
                            RETURN 'ignored';
                        END IF;
                    END IF;

                    IF send_number IS NOT NULL THEN
                        IF EXISTS (SELECT 1 FROM intake."SentNumbers" n WHERE n."SensorId" = target AND n."SendNumber" = send_number AND n."At" > received - interval '7 days') THEN
                            RETURN 'already';
                        END IF;
                        INSERT INTO intake."SentNumbers" ("SensorId", "SendNumber", "At") VALUES (target, send_number, received);
                    END IF;
                    UPDATE public."Sensors" s SET
                        "LastMessageAt" = received, "MessageCount" = s."MessageCount" + 1, "KeptDay" = today,
                        "KeptCount" = CASE WHEN s."KeptDay" = today THEN s."KeptCount" ELSE 0 END + 1,
                        "KeptBytes" = CASE WHEN s."KeptDay" = today THEN least(s."KeptBytes", 1000000000) ELSE 0 END + octet_length(payload)
                    WHERE s."Id" = target RETURNING * INTO found_sensor;
                    kept := found_sensor."KeptCount" <= (CASE WHEN found_sensor."Home" THEN 500000 WHEN found_sensor."QualifiedAt" IS NULL THEN 1440 ELSE 20000 END)
                        AND found_sensor."KeptBytes" <= (CASE WHEN found_sensor."Home" THEN 419430400 WHEN found_sensor."QualifiedAt" IS NULL THEN 2097152 ELSE 41943040 END);
                    -- Au-delà de sa place d'une journée, un capteur en service garde un message par minute et par adresse. Le
                    -- nombre d'adresses est limité : il pourrait en inventer une par message.
                    IF NOT kept AND (found_sensor."Home" OR found_sensor."QualifiedAt" IS NOT NULL) THEN
                        IF found_sensor."ThinnedAt" IS NULL OR (found_sensor."ThinnedAt" AT TIME ZONE 'UTC')::date <> today THEN
                            DELETE FROM intake."ThinnedTopics" t WHERE t."SensorId" = target;
                            UPDATE public."Sensors" s SET "ThinnedAt" = received WHERE s."Id" = target;
                        END IF;
                        UPDATE intake."ThinnedTopics" t SET "At" = received WHERE t."SensorId" = target AND t."Topic" = left(topic, 500)
                            AND date_trunc('minute', t."At") <> date_trunc('minute', received);
                        kept := FOUND;
                        IF NOT kept AND (SELECT count(*) FROM intake."ThinnedTopics" t WHERE t."SensorId" = target) < (CASE WHEN found_sensor."Home" THEN 300 ELSE 20 END) THEN
                            INSERT INTO intake."ThinnedTopics" ("SensorId", "Topic", "At") VALUES (target, left(topic, 500), received) ON CONFLICT DO NOTHING;
                            kept := FOUND;
                        END IF;
                    END IF;
                    IF kept THEN
                        INSERT INTO public."SensorMessages" ("Id", "At", "MeasuredAt", "AccountId", "SensorId", "Topic", "Client", "Payload", "Pasted", "Number")
                        VALUES (gen_random_uuid(), received, measured, found_sensor."AccountId", target, left(topic, 500), left(client, 200), payload, false, found_sensor."MessageCount");
                    ELSE
                        UPDATE public."Sensors" s SET "SkippedAt" = received WHERE s."Id" = target;
                        -- Une maison n'est pas un appareil : rien à compter pour elle.
                        INSERT INTO public."ReadingHours" ("DeviceId", "Hour", "AccountId", "Late", "Skipped")
                            SELECT d."Id", date_trunc('hour', received, 'UTC'), d."AccountId", 0, 1 FROM public."Devices" d WHERE d."Id" = target AND d."Bought"
                            ON CONFLICT ("DeviceId", "Hour") DO UPDATE SET "Skipped" = public."ReadingHours"."Skipped" + 1;
                    END IF;
                    PERFORM pg_notify('kiwibi_sensor_messages', found_sensor."AccountId" || '/' || found_sensor."PlaceId" || '/' || target);
                    RETURN CASE WHEN kept THEN 'kept' ELSE 'full' END;
                END
                $$;

                -- La porte de la version précédente s'en sert encore le temps d'une mise à jour.
                CREATE OR REPLACE FUNCTION intake.keep_message(sensor text, received timestamptz, client text, topic text, payload bytea)
                RETURNS boolean LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                    SELECT intake.keep(sensor, received, client, topic, payload, NULL, NULL, NULL, NULL) <> 'gone'
                $$;

                REVOKE ALL ON FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text) TO kiwibi_intake;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Une colonne ne se retire pas d'une vue : elle est refaite.
            migrationBuilder.Sql("""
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
                DROP FUNCTION intake.keep(text, timestamptz, text, text, bytea, timestamptz, text, text, text);
                DROP TABLE intake."SentNumbers";
                DELETE FROM partman.part_config WHERE parent_table = 'intake.SentNumbers';
                DELETE FROM public."Sensors" WHERE "Relay" OR "Serial" IS NOT NULL;
                DROP VIEW intake."SensorAccess";
                CREATE VIEW intake."SensorAccess" AS
                    SELECT s."Id", s."UserName", s."PasswordHash", s."Home", s."Home" OR s."Commanded" AS "Commanded"
                    FROM public."Sensors" s JOIN public."Accounts" a ON a."Id" = s."AccountId"
                    WHERE NOT s."Suspended" AND a."SuspendedAt" IS NULL
                        AND NOT EXISTS (SELECT 1 FROM public."Devices" d WHERE d."Id" = s."Id" AND d."DeletedAt" IS NOT NULL);
                GRANT SELECT ON intake."SensorAccess" TO kiwibi_intake;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Sensors_Sensors_SourceId",
                table: "Sensors");

            migrationBuilder.DropIndex(
                name: "IX_Sensors_SourceId_Serial",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "Relay",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "Serial",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "StatesAt",
                table: "Sensors");

            migrationBuilder.DropColumn(
                name: "MeasuredAt",
                table: "SensorMessages");
        }
    }
}
