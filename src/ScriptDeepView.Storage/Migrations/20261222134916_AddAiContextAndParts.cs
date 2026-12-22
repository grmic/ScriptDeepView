using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScriptDeepView.Storage.Migrations
{
    /// <inheritdoc />
    public partial class AddAiContextAndParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContextLength",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Parts",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContextLength",
                table: "AiAnalyses");

            migrationBuilder.DropColumn(
                name: "Parts",
                table: "AiAnalyses");
        }
    }
}
