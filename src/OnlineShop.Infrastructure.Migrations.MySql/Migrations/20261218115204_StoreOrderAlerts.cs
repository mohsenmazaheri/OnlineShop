using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineShop.Infrastructure.Migrations.MySql.Migrations
{
    /// <inheritdoc />
    public partial class StoreOrderAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "order_alerts",
                table: "store_settings",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: true); // The saved row keeps the alerts on, like a new shop.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "order_alerts",
                table: "store_settings");
        }
    }
}
