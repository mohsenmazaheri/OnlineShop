using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineShop.Infrastructure.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Campaigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "first_campaign",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "first_channel",
                table: "orders",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                // Orders placed before 10f have no recorded origin.
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<string>(
                name: "first_medium",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "first_referrer",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "first_source",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_campaign",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_channel",
                table: "orders",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                // Orders placed before 10f have no recorded origin.
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<string>(
                name: "last_medium",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_referrer",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_source",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "not_found_hits",
                columns: table => new
                {
                    path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    hits = table.Column<long>(type: "bigint", nullable: false),
                    first_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_referrer = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_not_found_hits", x => x.path);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_last_channel_ordered_utc",
                table: "orders",
                columns: new[] { "last_channel", "ordered_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_not_found_hits_last_seen_utc",
                table: "not_found_hits",
                column: "last_seen_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "not_found_hits");

            migrationBuilder.DropIndex(
                name: "ix_orders_last_channel_ordered_utc",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "first_campaign",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "first_channel",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "first_medium",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "first_referrer",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "first_source",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "last_campaign",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "last_channel",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "last_medium",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "last_referrer",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "last_source",
                table: "orders");
        }
    }
}
