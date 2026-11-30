using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixItNow.Api.Migrations
{
    /// <inheritdoc />
    public partial class SuggestedQuestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SuggestedQuestionId",
                table: "DiagnosisSessions",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SuggestedQuestionId",
                table: "DiagnosisSessions");
        }
    }
}
