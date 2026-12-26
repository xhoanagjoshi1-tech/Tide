using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tide.Cloud.Data.Migrations
{
    /// <inheritdoc />
    public partial class WebhookEventOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastEventAtUtc",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastEventAtUtc",
                table: "Subscriptions");
        }
    }
}
