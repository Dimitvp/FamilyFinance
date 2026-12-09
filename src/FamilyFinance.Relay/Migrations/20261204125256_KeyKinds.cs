using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Relay.Migrations
{
    /// <inheritdoc />
    public partial class KeyKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Devices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Keys already in use as members: they signed batches or certificates, or were vouched for. A device key
            // never does either, so none is marked by mistake (and a member key left unmarked only keeps the old rule).
            migrationBuilder.Sql("""
                UPDATE "Devices" AS d SET "Kind" = 1
                WHERE EXISTS (SELECT 1 FROM "Batches" b WHERE b."FamilyId" = d."FamilyId" AND b."Signer" = d."PublicKey")
                   OR EXISTS (SELECT 1 FROM "Certificates" c WHERE c."FamilyId" = d."FamilyId"
                              AND (encode(c."Issuer", 'base64') = d."PublicKey" OR encode(c."SubjectSigningKey", 'base64') = d."PublicKey"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Devices");
        }
    }
}
