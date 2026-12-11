using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BloodLink.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequestVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VerificationRequests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BloodRequestId = table.Column<long>(type: "bigint", nullable: true),
                    HospitalId = table.Column<long>(type: "bigint", nullable: true),
                    SubmittedByUserId = table.Column<long>(type: "bigint", nullable: false),
                    ReviewedByUserId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerificationRequests", x => x.Id);
                    table.CheckConstraint("CK_VerificationRequests_Decision", "([Status] = 0 AND [ReviewedByUserId] IS NULL AND [ReviewedAtUtc] IS NULL AND [DecisionReason] IS NULL)\r\nOR ([Status] IN (1, 2) AND [ReviewedByUserId] IS NOT NULL AND [ReviewedAtUtc] IS NOT NULL\r\n    AND [ReviewedAtUtc] >= [CreatedAtUtc]\r\n    AND ([Status] = 1 OR LEN(LTRIM(RTRIM(COALESCE([DecisionReason], N'')))) > 0))");
                    table.CheckConstraint("CK_VerificationRequests_Target", "([BloodRequestId] IS NULL AND [HospitalId] IS NOT NULL) OR ([BloodRequestId] IS NOT NULL AND [HospitalId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_VerificationRequests_BloodRequests_BloodRequestId",
                        column: x => x.BloodRequestId,
                        principalTable: "BloodRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerificationRequests_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerificationRequests_Users_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerificationRequests_Users_SubmittedByUserId",
                        column: x => x.SubmittedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VerificationRequests_BloodRequestId",
                table: "VerificationRequests",
                column: "BloodRequestId",
                unique: true,
                filter: "[BloodRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VerificationRequests_HospitalId",
                table: "VerificationRequests",
                column: "HospitalId",
                unique: true,
                filter: "[HospitalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VerificationRequests_ReviewedByUserId",
                table: "VerificationRequests",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VerificationRequests_Status_CreatedAtUtc_Id",
                table: "VerificationRequests",
                columns: new[] { "Status", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_VerificationRequests_SubmittedByUserId",
                table: "VerificationRequests",
                column: "SubmittedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VerificationRequests");
        }
    }
}
