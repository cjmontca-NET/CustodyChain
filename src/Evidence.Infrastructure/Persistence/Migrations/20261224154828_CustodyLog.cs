using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evidence.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustodyLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CurrentCustodian",
                table: "evidence_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            // Items registered in phase 1 are in the custody of whoever uploaded them.
            migrationBuilder.Sql("UPDATE evidence_items SET \"CurrentCustodian\" = \"UploadedBy\";");

            migrationBuilder.CreateTable(
                name: "custody_events",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseFileId = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DetailsJson = table.Column<string>(type: "text", nullable: false),
                    PreviousHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_custody_events", x => x.Sequence);
                });

            migrationBuilder.CreateIndex(
                name: "IX_custody_events_CaseFileId_Sequence",
                table: "custody_events",
                columns: new[] { "CaseFileId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_custody_events_EvidenceItemId_Sequence",
                table: "custody_events",
                columns: new[] { "EvidenceItemId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_custody_events_Id",
                table: "custody_events",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_custody_events_PreviousHash",
                table: "custody_events",
                column: "PreviousHash",
                unique: true);

            // Business rule 7, enforced in the database: UPDATE, DELETE and TRUNCATE on the custody log fail
            // for every role. Whoever owns the table (or a superuser) could still disable the triggers, but
            // that cannot go unnoticed: hash-chain verification fails and, from phase 4, the on-chain roots
            // no longer match.
            migrationBuilder.Sql(@"
CREATE FUNCTION custody_events_append_only() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'custody_events is append-only: % is not allowed', TG_OP
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;");

            migrationBuilder.Sql(@"
CREATE TRIGGER custody_events_no_update_delete
BEFORE UPDATE OR DELETE ON custody_events
FOR EACH ROW EXECUTE FUNCTION custody_events_append_only();");

            migrationBuilder.Sql(@"
CREATE TRIGGER custody_events_no_truncate
BEFORE TRUNCATE ON custody_events
FOR EACH STATEMENT EXECUTE FUNCTION custody_events_append_only();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS custody_events_no_truncate ON custody_events;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS custody_events_no_update_delete ON custody_events;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS custody_events_append_only();");

            migrationBuilder.DropTable(
                name: "custody_events");

            migrationBuilder.DropColumn(
                name: "CurrentCustodian",
                table: "evidence_items");
        }
    }
}
