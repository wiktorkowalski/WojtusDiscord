using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class AddGatewayFrames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "gateway_frames",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuidv7()"),
                event_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                guild_discord_id = table.Column<long>(type: "bigint", nullable: false),
                sequence = table.Column<int>(type: "integer", nullable: true),
                payload_json = table.Column<string>(type: "text", nullable: false),
                received_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gateway_frames", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_gateway_frames_event_name_received_at_utc",
            table: "gateway_frames",
            columns: new[] { "event_name", "received_at_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_gateway_frames_received_at_utc",
            table: "gateway_frames",
            column: "received_at_utc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "gateway_frames");
    }
}
