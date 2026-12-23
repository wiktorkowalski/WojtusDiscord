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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "voice_started_at_utc",
            table: "channel_events");

        migrationBuilder.DropColumn(
            name: "voice_status",
            table: "channel_events");
    }
}
