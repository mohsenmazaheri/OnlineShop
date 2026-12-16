using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineShop.Infrastructure.Migrations.PostgreSql.Migrations
{
    /// <summary>
    /// Phase 11b (large catalogues): "newest first" reads an index instead of sorting every product, and "did you mean"
    /// finds documents with a similar word in the keywords through pg_trgm (the title already has such an index) instead
    /// of reading every document of the language.
    /// </summary>
    public partial class LargeCatalogIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_products_created_utc_public_number",
                table: "products",
                columns: new[] { "created_utc", "public_number" });

            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_search_documents_keywords_trgm ON search_documents USING GIN (keywords gin_trgm_ops);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX ix_search_documents_keywords_trgm;");

            migrationBuilder.DropIndex(
                name: "ix_products_created_utc_public_number",
                table: "products");
        }
    }
}
