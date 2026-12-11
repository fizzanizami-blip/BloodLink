using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace BloodLink.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoreDomainSpatial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BloodGroups",
                columns: table => new
                {
                    Id = table.Column<short>(type: "smallint", nullable: false),
                    Abo = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    RhPositive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BloodGroups", x => x.Id);
                    table.CheckConstraint("CK_BloodGroups_Abo", "[Abo] IN ('O', 'A', 'B', 'AB')");
                });

            migrationBuilder.CreateTable(
                name: "Hospitals",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Area = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Location = table.Column<Point>(type: "geography", nullable: false),
                    IsVerified = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Hospitals", x => x.Id);
                    table.CheckConstraint("CK_Hospitals_Location", "[Location].STSrid = 4326 AND [Location].STIsEmpty() = 0");
                });

            migrationBuilder.CreateTable(
                name: "BloodGroupCompatibility",
                columns: table => new
                {
                    DonorBloodGroupId = table.Column<short>(type: "smallint", nullable: false),
                    RecipientBloodGroupId = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BloodGroupCompatibility", x => new { x.DonorBloodGroupId, x.RecipientBloodGroupId });
                    table.ForeignKey(
                        name: "FK_BloodGroupCompatibility_BloodGroups_DonorBloodGroupId",
                        column: x => x.DonorBloodGroupId,
                        principalTable: "BloodGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BloodGroupCompatibility_BloodGroups_RecipientBloodGroupId",
                        column: x => x.RecipientBloodGroupId,
                        principalTable: "BloodGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DonorProfiles",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    BloodGroupId = table.Column<short>(type: "smallint", nullable: false),
                    BirthDate = table.Column<DateOnly>(type: "date", nullable: false),
                    City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Area = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    PrivateLocation = table.Column<Point>(type: "geography", nullable: true),
                    LocationConsentAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    PreferredRadiusKm = table.Column<short>(type: "smallint", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    WantsRequestAlerts = table.Column<bool>(type: "bit", nullable: false),
                    LastReportedDonationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonorProfiles", x => x.UserId);
                    table.CheckConstraint("CK_DonorProfiles_Location", "[PrivateLocation] IS NULL OR ([LocationConsentAtUtc] IS NOT NULL AND [PrivateLocation].STSrid = 4326 AND [PrivateLocation].STIsEmpty() = 0)");
                    table.CheckConstraint("CK_DonorProfiles_Radius", "[PreferredRadiusKm] BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "FK_DonorProfiles_BloodGroups_BloodGroupId",
                        column: x => x.BloodGroupId,
                        principalTable: "BloodGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DonorProfiles_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BloodRequests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequesterId = table.Column<long>(type: "bigint", nullable: false),
                    HospitalId = table.Column<long>(type: "bigint", nullable: false),
                    BloodGroupId = table.Column<short>(type: "smallint", nullable: false),
                    ClientRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitsRequested = table.Column<short>(type: "smallint", nullable: false),
                    ExternalUnitsConfirmed = table.Column<short>(type: "smallint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    Urgency = table.Column<byte>(type: "tinyint", nullable: false),
                    RequiredByUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Contact = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BloodRequests", x => x.Id);
                    table.CheckConstraint("CK_BloodRequests_Deadline", "[RequiredByUtc] > [CreatedAtUtc]");
                    table.CheckConstraint("CK_BloodRequests_Status", "[Status] BETWEEN 0 AND 6");
                    table.CheckConstraint("CK_BloodRequests_Units", "[UnitsRequested] > 0 AND [ExternalUnitsConfirmed] BETWEEN 0 AND [UnitsRequested]");
                    table.CheckConstraint("CK_BloodRequests_Urgency", "[Urgency] BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_BloodRequests_BloodGroups_BloodGroupId",
                        column: x => x.BloodGroupId,
                        principalTable: "BloodGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BloodRequests_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BloodRequests_Users_RequesterId",
                        column: x => x.RequesterId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HospitalVerifiers",
                columns: table => new
                {
                    HospitalId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    GrantedByUserId = table.Column<long>(type: "bigint", nullable: false),
                    GrantedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HospitalVerifiers", x => new { x.HospitalId, x.UserId });
                    table.ForeignKey(
                        name: "FK_HospitalVerifiers_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalVerifiers_Users_GrantedByUserId",
                        column: x => x.GrantedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalVerifiers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ActivityLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorUserId = table.Column<long>(type: "bigint", nullable: true),
                    RequestId = table.Column<long>(type: "bigint", nullable: true),
                    Action = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false),
                    EntityKey = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ActivityLogs_BloodRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "BloodRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ActivityLogs_Users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DonorResponses",
                columns: table => new
                {
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    DonorId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    InvitedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RespondedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ReservationExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonorResponses", x => new { x.RequestId, x.DonorId });
                    table.CheckConstraint("CK_DonorResponses_Reservation", "[Status] <> 1 OR [ReservationExpiresAtUtc] IS NOT NULL");
                    table.CheckConstraint("CK_DonorResponses_Status", "[Status] BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_DonorResponses_BloodRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "BloodRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DonorResponses_DonorProfiles_DonorId",
                        column: x => x.DonorId,
                        principalTable: "DonorProfiles",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Notifications",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecipientId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    EventKey = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    Priority = table.Column<byte>(type: "tinyint", nullable: false),
                    RequestStatus = table.Column<byte>(type: "tinyint", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DispatchedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.Id);
                    table.CheckConstraint("CK_Notifications_Dispatch", "[AttemptCount] >= 0 AND (([LeaseId] IS NULL AND [LeaseExpiresAtUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseExpiresAtUtc] IS NOT NULL))");
                    table.CheckConstraint("CK_Notifications_Type", "[Type] BETWEEN 0 AND 4 AND [Priority] BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_Notifications_BloodRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "BloodRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Notifications_Users_RecipientId",
                        column: x => x.RecipientId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Donations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    DonorId = table.Column<long>(type: "bigint", nullable: false),
                    HospitalId = table.Column<long>(type: "bigint", nullable: false),
                    Units = table.Column<short>(type: "smallint", nullable: false),
                    DonatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ConfirmedByUserId = table.Column<long>(type: "bigint", nullable: false),
                    ConfirmationAuthority = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Donations", x => x.Id);
                    table.CheckConstraint("CK_Donations_Confirmation", "[ConfirmedAtUtc] >= [DonatedAtUtc] AND [ConfirmationAuthority] BETWEEN 0 AND 2");
                    table.CheckConstraint("CK_Donations_Units", "[Units] = 1");
                    table.ForeignKey(
                        name: "FK_Donations_DonorResponses_RequestId_DonorId",
                        columns: x => new { x.RequestId, x.DonorId },
                        principalTable: "DonorResponses",
                        principalColumns: new[] { "RequestId", "DonorId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Donations_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Donations_Users_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "BloodGroups",
                columns: new[] { "Id", "Abo", "RhPositive" },
                values: new object[,]
                {
                    { (short)1, "O", false },
                    { (short)2, "O", true },
                    { (short)3, "A", false },
                    { (short)4, "A", true },
                    { (short)5, "B", false },
                    { (short)6, "B", true },
                    { (short)7, "AB", false },
                    { (short)8, "AB", true }
                });

            migrationBuilder.InsertData(
                table: "BloodGroupCompatibility",
                columns: new[] { "DonorBloodGroupId", "RecipientBloodGroupId" },
                values: new object[,]
                {
                    { (short)1, (short)1 },
                    { (short)1, (short)2 },
                    { (short)1, (short)3 },
                    { (short)1, (short)4 },
                    { (short)1, (short)5 },
                    { (short)1, (short)6 },
                    { (short)1, (short)7 },
                    { (short)1, (short)8 },
                    { (short)2, (short)2 },
                    { (short)2, (short)4 },
                    { (short)2, (short)6 },
                    { (short)2, (short)8 },
                    { (short)3, (short)3 },
                    { (short)3, (short)4 },
                    { (short)3, (short)7 },
                    { (short)3, (short)8 },
                    { (short)4, (short)4 },
                    { (short)4, (short)8 },
                    { (short)5, (short)5 },
                    { (short)5, (short)6 },
                    { (short)5, (short)7 },
                    { (short)5, (short)8 },
                    { (short)6, (short)6 },
                    { (short)6, (short)8 },
                    { (short)7, (short)7 },
                    { (short)7, (short)8 },
                    { (short)8, (short)8 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_ActorUserId_OccurredAtUtc",
                table: "ActivityLogs",
                columns: new[] { "ActorUserId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_RequestId_OccurredAtUtc",
                table: "ActivityLogs",
                columns: new[] { "RequestId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_BloodGroupCompatibility_RecipientBloodGroupId",
                table: "BloodGroupCompatibility",
                column: "RecipientBloodGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodGroups_Abo_RhPositive",
                table: "BloodGroups",
                columns: new[] { "Abo", "RhPositive" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BloodRequests_BloodGroupId",
                table: "BloodRequests",
                column: "BloodGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodRequests_HospitalId",
                table: "BloodRequests",
                column: "HospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodRequests_RequesterId_ClientRequestId",
                table: "BloodRequests",
                columns: new[] { "RequesterId", "ClientRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BloodRequests_RequesterId_CreatedAtUtc",
                table: "BloodRequests",
                columns: new[] { "RequesterId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_BloodRequests_Status_RequiredByUtc",
                table: "BloodRequests",
                columns: new[] { "Status", "RequiredByUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Donations_ConfirmedByUserId",
                table: "Donations",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Donations_DonorId_DonatedAtUtc",
                table: "Donations",
                columns: new[] { "DonorId", "DonatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Donations_HospitalId",
                table: "Donations",
                column: "HospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_Donations_RequestId_DonorId",
                table: "Donations",
                columns: new[] { "RequestId", "DonorId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DonorProfiles_BloodGroupId",
                table: "DonorProfiles",
                column: "BloodGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_DonorProfiles_IsAvailable_BloodGroupId",
                table: "DonorProfiles",
                columns: new[] { "IsAvailable", "BloodGroupId" });

            migrationBuilder.CreateIndex(
                name: "IX_DonorResponses_ActiveDonor",
                table: "DonorResponses",
                column: "DonorId",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DonorResponses_DonorId_Status",
                table: "DonorResponses",
                columns: new[] { "DonorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DonorResponses_Status_ReservationExpiresAtUtc",
                table: "DonorResponses",
                columns: new[] { "Status", "ReservationExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Hospitals_City_IsVerified",
                table: "Hospitals",
                columns: new[] { "City", "IsVerified" });

            migrationBuilder.CreateIndex(
                name: "IX_HospitalVerifiers_GrantedByUserId",
                table: "HospitalVerifiers",
                column: "GrantedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalVerifiers_UserId",
                table: "HospitalVerifiers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_NextAttemptAtUtc_Id",
                table: "Notifications",
                columns: new[] { "NextAttemptAtUtc", "Id" },
                filter: "[DispatchedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RecipientId_EventKey",
                table: "Notifications",
                columns: new[] { "RecipientId", "EventKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RecipientId_Id",
                table: "Notifications",
                columns: new[] { "RecipientId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RecipientId_ReadAtUtc_Priority_Id",
                table: "Notifications",
                columns: new[] { "RecipientId", "ReadAtUtc", "Priority", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RequestId",
                table: "Notifications",
                column: "RequestId");

            migrationBuilder.Sql("""
                CREATE SPATIAL INDEX [IX_DonorProfiles_PrivateLocation]
                ON [DonorProfiles] ([PrivateLocation]) USING GEOGRAPHY_AUTO_GRID;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityLogs");

            migrationBuilder.DropTable(
                name: "BloodGroupCompatibility");

            migrationBuilder.DropTable(
                name: "Donations");

            migrationBuilder.DropTable(
                name: "HospitalVerifiers");

            migrationBuilder.DropTable(
                name: "Notifications");

            migrationBuilder.DropTable(
                name: "DonorResponses");

            migrationBuilder.DropTable(
                name: "BloodRequests");

            migrationBuilder.DropTable(
                name: "DonorProfiles");

            migrationBuilder.DropTable(
                name: "Hospitals");

            migrationBuilder.DropTable(
                name: "BloodGroups");
        }
    }
}
