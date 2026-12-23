using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class AddMessageDetails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "forward_json",
            table: "messages",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "poll_json",
            table: "messages",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "stickers_json",
            table: "messages",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "type",
            table: "messages",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "forward_json",
            table: "messages");

        migrationBuilder.DropColumn(
            name: "poll_json",
            table: "messages");

        migrationBuilder.DropColumn(
            name: "stickers_json",
            table: "messages");

        migrationBuilder.DropColumn(
            name: "type",
            table: "messages");
    }
}
