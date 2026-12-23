using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VykazPrace.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerOfficialName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OfficialName",
                table: "Customers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OfficialName",
                table: "Customers");
        }
    }
}
