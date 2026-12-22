using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScriptDeepView.Storage.Migrations
{
    /// <inheritdoc />
    public partial class AddAiAnalysisAndLanguageLearning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AiAnalyzedCount",
                table: "Scans",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AiModel",
                table: "Scans",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiProvider",
                table: "Scans",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CompletionTokens",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromptTokens",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Risk",
                table: "AiAnalyses",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Truncated",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "LanguageCorrections",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Path = table.Column<string>(type: "TEXT", nullable: false),
                    Extension = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    Interpreter = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Language = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    Features = table.Column<string>(type: "TEXT", maxLength: 8192, nullable: false),
                    Sample = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LanguageCorrections", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LanguageCorrections_Sha256",
                table: "LanguageCorrections",
                column: "Sha256",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LanguageCorrections");

            migrationBuilder.DropColumn(
                name: "AiAnalyzedCount",
                table: "Scans");

            migrationBuilder.DropColumn(
                name: "AiModel",
                table: "Scans");

            migrationBuilder.DropColumn(
                name: "AiProvider",
                table: "Scans");

            migrationBuilder.DropColumn(
                name: "CompletionTokens",
                table: "AiAnalyses");

            migrationBuilder.DropColumn(
                name: "PromptTokens",
                table: "AiAnalyses");

            migrationBuilder.DropColumn(
                name: "Risk",
                table: "AiAnalyses");

            migrationBuilder.DropColumn(
                name: "Truncated",
                table: "AiAnalyses");
        }
    }
}
