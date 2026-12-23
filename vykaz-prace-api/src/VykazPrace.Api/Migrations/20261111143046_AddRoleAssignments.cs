using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VykazPrace.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.Sql("UPDATE \"Users\" SET \"Role\" = 'Worker';");

            migrationBuilder.CreateTable(
                name: "ControllerWorkerAssignments",
                columns: table => new
                {
                    ControllerId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ControllerWorkerAssignments", x => new { x.ControllerId, x.WorkerId });
                    table.ForeignKey(
                        name: "FK_ControllerWorkerAssignments_Users_ControllerId",
                        column: x => x.ControllerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ControllerWorkerAssignments_Users_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkerCustomerAssignments",
                columns: table => new
                {
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerCustomerAssignments", x => new { x.WorkerId, x.CustomerId });
                    table.ForeignKey(
                        name: "FK_WorkerCustomerAssignments_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WorkerCustomerAssignments_Users_WorkerId",
                        column: x => x.WorkerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "\"Role\" IN ('SuperAdmin', 'Controller', 'Worker')");

            migrationBuilder.CreateIndex(
                name: "IX_ControllerWorkerAssignments_WorkerId",
                table: "ControllerWorkerAssignments",
                column: "WorkerId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerCustomerAssignments_CustomerId",
                table: "WorkerCustomerAssignments",
                column: "CustomerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.Sql("UPDATE \"Users\" SET \"Role\" = CASE WHEN \"Role\" = 'SuperAdmin' THEN 'admin' ELSE 'worker' END;");

            migrationBuilder.DropTable(
                name: "ControllerWorkerAssignments");

            migrationBuilder.DropTable(
                name: "WorkerCustomerAssignments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "\"Role\" IN ('admin', 'worker')");
        }
    }
}
