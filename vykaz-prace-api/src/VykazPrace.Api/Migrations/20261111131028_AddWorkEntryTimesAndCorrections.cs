using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VykazPrace.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkEntryTimesAndCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CalculatedHours",
                table: "Entries",
                type: "numeric(4,2)",
                precision: 4,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "EndTime",
                table: "Entries",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "StartTime",
                table: "Entries",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Entries_CalculatedHours",
                table: "Entries",
                sql: "\"CalculatedHours\" IS NULL OR (\"CalculatedHours\" > 0 AND \"CalculatedHours\" <= 24)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Entries_TimeRange",
                table: "Entries",
                sql: "(\"StartTime\" IS NULL AND \"EndTime\" IS NULL) OR (\"StartTime\" IS NOT NULL AND \"EndTime\" IS NOT NULL AND \"EndTime\" > \"StartTime\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Entries_CalculatedHours",
                table: "Entries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Entries_TimeRange",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "CalculatedHours",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "EndTime",
                table: "Entries");

            migrationBuilder.DropColumn(
                name: "StartTime",
                table: "Entries");
        }
    }
}
