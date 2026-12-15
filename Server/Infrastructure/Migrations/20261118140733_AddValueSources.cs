using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.Instance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddValueSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Sources",
                table: "InstanceMetadata",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Sources",
                table: "InstanceMetadata");
        }
    }
}
