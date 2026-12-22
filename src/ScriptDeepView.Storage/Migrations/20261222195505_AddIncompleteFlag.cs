using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScriptDeepView.Storage.Migrations
{
    /// <inheritdoc />
    public partial class AddIncompleteFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Incomplete",
                table: "ScriptFiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Incomplete",
                table: "ScriptFiles");
        }
    }
}
