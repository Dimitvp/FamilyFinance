using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShoppingGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                table: "ShoppingItems",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ShoppingGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ShoppingGroupChoices",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    GroupId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingGroupChoices", x => x.Key);
                    table.ForeignKey(
                        name: "FK_ShoppingGroupChoices_ShoppingGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "ShoppingGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingItems_GroupId",
                table: "ShoppingItems",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingGroupChoices_GroupId",
                table: "ShoppingGroupChoices",
                column: "GroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_ShoppingItems_ShoppingGroups_GroupId",
                table: "ShoppingItems",
                column: "GroupId",
                principalTable: "ShoppingGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ShoppingItems_ShoppingGroups_GroupId",
                table: "ShoppingItems");

            migrationBuilder.DropTable(
                name: "ShoppingGroupChoices");

            migrationBuilder.DropTable(
                name: "ShoppingGroups");

            migrationBuilder.DropIndex(
                name: "IX_ShoppingItems_GroupId",
                table: "ShoppingItems");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "ShoppingItems");
        }
    }
}
