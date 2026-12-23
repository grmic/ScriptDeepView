using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScriptDeepView.Storage.Migrations
{
    /// <inheritdoc />
    public partial class AddSignaturesAndReviewExamples : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Signature",
                table: "ScriptFiles",
                type: "TEXT",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignatureIssuer",
                table: "ScriptFiles",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignatureSigner",
                table: "ScriptFiles",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignatureThumbprint",
                table: "ScriptFiles",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SignatureTimestampUtc",
                table: "ScriptFiles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Example",
                table: "FindingAnnotations",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "FindingAnnotations",
                type: "TEXT",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExampleCount",
                table: "AiAnalyses",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExamplesKey",
                table: "AiAnalyses",
                type: "TEXT",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Signature",
                table: "ScriptFiles");

            migrationBuilder.DropColumn(
                name: "SignatureIssuer",
                table: "ScriptFiles");

            migrationBuilder.DropColumn(
                name: "SignatureSigner",
                table: "ScriptFiles");

            migrationBuilder.DropColumn(
                name: "SignatureThumbprint",
                table: "ScriptFiles");

            migrationBuilder.DropColumn(
                name: "SignatureTimestampUtc",
                table: "ScriptFiles");

            migrationBuilder.DropColumn(
                name: "Example",
                table: "FindingAnnotations");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "FindingAnnotations");

            migrationBuilder.DropColumn(
                name: "ExampleCount",
                table: "AiAnalyses");

            migrationBuilder.DropColumn(
                name: "ExamplesKey",
                table: "AiAnalyses");
        }
    }
}
