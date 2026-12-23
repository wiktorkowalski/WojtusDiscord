using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class AddChangeHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "changes_json",
            table: "role_events",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "changes_json",
            table: "guild_events",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "changes_json",
            table: "channel_events",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "user_avatar_history",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                avatar_hash_before = table.Column<string>(type: "text", nullable: true),
                avatar_hash_after = table.Column<string>(type: "text", nullable: true),
                changed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_avatar_history", x => x.id);
                table.ForeignKey(
                    name: "fk_user_avatar_history_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_user_avatar_history_changed_at_utc",
            table: "user_avatar_history",
            column: "changed_at_utc");

        migrationBuilder.CreateIndex(
            name: "ix_user_avatar_history_user_id",
            table: "user_avatar_history",
            column: "user_id");

        // The avatar history is open to the query role like user_name_history. An audit log entry now holds the
        // channel it is about in its options (a deleted or pinned message, a moved member), so it follows that
        // channel's visibility, as message_events and pin_events do. Action 73 (bulk
        // delete) holds its channel as the target. Action 192 (a voice channel status was set)
        // also holds the text a member wrote, so it is visible only when it names a known visible channel.
        migrationBuilder.Sql("""
            DO $do$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'wojtus_query') THEN
                    GRANT SELECT ON TABLE user_avatar_history TO wojtus_query;

                    ALTER TABLE audit_log_events ENABLE ROW LEVEL SECURITY;
                    DROP POLICY IF EXISTS query_sandbox_visible ON audit_log_events;
                    CREATE POLICY query_sandbox_visible ON audit_log_events FOR SELECT TO wojtus_query
                        USING ((options_json->>'channel_id' IS NULL
                                OR (options_json->>'channel_id')::bigint NOT IN (SELECT unnest(public.query_sandbox_hidden_channel_ids())))
                               AND (action_type <> 73
                                OR target_discord_id NOT IN (SELECT unnest(public.query_sandbox_hidden_channel_ids())))
                               AND (action_type <> 192
                                OR COALESCE((options_json->>'channel_id')::bigint, target_discord_id) IN (SELECT discord_id FROM public.channels
                                    WHERE discord_id NOT IN (SELECT unnest(public.query_sandbox_hidden_channel_ids())))));
                END IF;
            END
            $do$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP POLICY IF EXISTS query_sandbox_visible ON audit_log_events;
            ALTER TABLE audit_log_events DISABLE ROW LEVEL SECURITY;
            """);

        migrationBuilder.DropTable(
            name: "user_avatar_history");

        migrationBuilder.DropColumn(
            name: "changes_json",
            table: "role_events");

        migrationBuilder.DropColumn(
            name: "changes_json",
            table: "guild_events");

        migrationBuilder.DropColumn(
            name: "changes_json",
            table: "channel_events");
    }
}
