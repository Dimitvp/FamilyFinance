using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SyncChangeLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SyncEvents",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TableName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    RowKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ColumnName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: true),
                    Clock = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Device = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Published = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncEvents", x => x.Sequence);
                });

            migrationBuilder.CreateTable(
                name: "SyncPendingRows",
                columns: table => new
                {
                    TableName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    RowKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncPendingRows", x => new { x.TableName, x.RowKey });
                });

            migrationBuilder.CreateTable(
                name: "SyncState",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Value = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncState", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SyncEvents_Clock_TableName_RowKey_ColumnName",
                table: "SyncEvents",
                columns: new[] { "Clock", "TableName", "RowKey", "ColumnName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncEvents_Device_Published",
                table: "SyncEvents",
                columns: new[] { "Device", "Published" });

            migrationBuilder.CreateIndex(
                name: "IX_SyncEvents_TableName_RowKey_ColumnName_Clock",
                table: "SyncEvents",
                columns: new[] { "TableName", "RowKey", "ColumnName", "Clock" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SyncEvents");

            migrationBuilder.DropTable(
                name: "SyncPendingRows");

            migrationBuilder.DropTable(
                name: "SyncState");
        }
    }
}
