using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class AddVoiceChannelEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "voice_started_at_utc",
            table: "channel_events",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "voice_status",
            table: "channel_events",
            type: "text",
            nullable: true);

        // #460: a member writes the status text, so the query role must not read it for a hidden channel. The other
        // rows of the table stay visible (ADR-0006: channel metadata). 4 = ChannelEventType.VoiceStatusUpdated.
        migrationBuilder.Sql("""
            DO $do$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'wojtus_query') THEN
                    ALTER TABLE channel_events ENABLE ROW LEVEL SECURITY;
                    DROP POLICY IF EXISTS query_sandbox_visible ON channel_events;
                    CREATE POLICY query_sandbox_visible ON channel_events FOR SELECT TO wojtus_query
                        USING (event_type <> 4
                               OR channel_discord_id NOT IN (SELECT unnest(public.query_sandbox_hidden_channel_ids())));
                END IF;
            END
            $do$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP POLICY IF EXISTS query_sandbox_visible ON channel_events;
            ALTER TABLE channel_events DISABLE ROW LEVEL SECURITY;
            """);

        migrationBuilder.DropColumn(
            name: "voice_started_at_utc",
            table: "channel_events");

        migrationBuilder.DropColumn(
            name: "voice_status",
            table: "channel_events");
    }
}
