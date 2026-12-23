using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VykazPrace.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddExtraHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ExtraHours",
                table: "Entries",
                type: "numeric(4,2)",
                precision: 4,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Entries_ExtraHours",
                table: "Entries",
                sql: "\"ExtraHours\" >= 0 AND \"ExtraHours\" <= 24");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Entries_ExtraHours",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "ExtraHours",
                table: "Entries");
        }
    }
}
