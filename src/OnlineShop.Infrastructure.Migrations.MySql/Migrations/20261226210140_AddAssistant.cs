using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineShop.Infrastructure.Migrations.MySql.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_conversations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false),
                    customer_id = table.Column<string>(type: "varchar(450)", maxLength: 450, nullable: true, collation: "utf8mb4_bin"),
                    guest_token_hash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true, collation: "utf8mb4_bin"),
                    locale = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false, collation: "utf8mb4_bin"),
                    last_number = table.Column<int>(type: "int", nullable: false),
                    last_message_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    busy_until_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ended_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    created_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    modified_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    is_deleted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_conversations", x => x.id);
                    table.ForeignKey(
                        name: "fk_assistant_conversations_users_customer_id",
                        column: x => x.customer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "assistant_days",
                columns: table => new
                {
                    day = table.Column<DateTime>(type: "date", nullable: false),
                    questions = table.Column<int>(type: "int", nullable: false),
                    answers = table.Column<int>(type: "int", nullable: false),
                    unanswered = table.Column<int>(type: "int", nullable: false),
                    failed = table.Column<int>(type: "int", nullable: false),
                    helpful = table.Column<int>(type: "int", nullable: false),
                    not_helpful = table.Column<int>(type: "int", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    answer_milliseconds = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_days", x => x.day);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "assistant_texts",
                columns: table => new
                {
                    locale = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false, collation: "utf8mb4_bin"),
                    greeting = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false, collation: "utf8mb4_bin"),
                    knowledge = table.Column<string>(type: "varchar(3000)", maxLength: 3000, nullable: false, collation: "utf8mb4_bin")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_texts", x => x.locale);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "assistant_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "char(36)", nullable: false),
                    conversation_id = table.Column<Guid>(type: "char(36)", nullable: false),
                    number = table.Column<int>(type: "int", nullable: false),
                    from_customer = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    body = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: false, collation: "utf8mb4_bin"),
                    products = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, collation: "utf8mb4_bin"),
                    unanswered = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    offer_human = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    helpful = table.Column<bool>(type: "tinyint(1)", nullable: true),
                    created_utc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    modified_utc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    is_deleted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_messages", x => x.id);
                    table.ForeignKey(
                        name: "fk_assistant_messages_assistant_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "assistant_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_assistant_conversations_customer_id_last_message_utc",
                table: "assistant_conversations",
                columns: new[] { "customer_id", "last_message_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_assistant_conversations_guest_token_hash",
                table: "assistant_conversations",
                column: "guest_token_hash");

            migrationBuilder.CreateIndex(
                name: "ix_assistant_conversations_last_message_utc",
                table: "assistant_conversations",
                column: "last_message_utc");

            migrationBuilder.CreateIndex(
                name: "ix_assistant_messages_conversation_id_number",
                table: "assistant_messages",
                columns: new[] { "conversation_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_assistant_messages_created_utc",
                table: "assistant_messages",
                column: "created_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_days");

            migrationBuilder.DropTable(
                name: "assistant_messages");

            migrationBuilder.DropTable(
                name: "assistant_texts");

            migrationBuilder.DropTable(
                name: "assistant_conversations");
        }
    }
}
