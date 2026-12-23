using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VykazPrace.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddNonBillableFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsNonBillable",
                table: "Entries",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsNonBillable",
                table: "Entries");
        }
    }
}
