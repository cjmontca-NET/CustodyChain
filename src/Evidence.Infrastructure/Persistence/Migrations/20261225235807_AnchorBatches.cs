using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Evidence.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnchorBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "anchor_batches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false),
                    FromSequence = table.Column<long>(type: "bigint", nullable: false),
                    ToSequence = table.Column<long>(type: "bigint", nullable: false),
                    MerkleRoot = table.Column<string>(type: "character varying(66)", maxLength: 66, nullable: false),
                    ChainId = table.Column<long>(type: "bigint", nullable: false),
                    ContractAddress = table.Column<string>(type: "character varying(42)", maxLength: 42, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TxHash = table.Column<string>(type: "character varying(66)", maxLength: 66, nullable: true),
                    BlockNumber = table.Column<long>(type: "bigint", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_anchor_batches", x => x.Id);
                    table.CheckConstraint("ck_anchor_batches_range", "\"FromSequence\" >= 1 AND \"FromSequence\" <= \"ToSequence\"");
                });

            migrationBuilder.CreateTable(
                name: "anchor_deployments",
                columns: table => new
                {
                    ChainId = table.Column<long>(type: "bigint", nullable: false),
                    Address = table.Column<string>(type: "character varying(42)", maxLength: 42, nullable: false),
                    TxHash = table.Column<string>(type: "character varying(66)", maxLength: 66, nullable: false),
                    DeployedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_anchor_deployments", x => new { x.ChainId, x.Address });
                });

            migrationBuilder.CreateIndex(
                name: "IX_anchor_batches_FromSequence",
                table: "anchor_batches",
                column: "FromSequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_anchor_batches_Status",
                table: "anchor_batches",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_anchor_batches_ToSequence",
                table: "anchor_batches",
                column: "ToSequence",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "anchor_batches");

            migrationBuilder.DropTable(
                name: "anchor_deployments");
        }
    }
}
