using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Extended.Server.Migrations;

/// <inheritdoc />
public partial class _20261228051139_AddInjectionControl : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "injection_machine_grant",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                DeviceHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                Note = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_injection_machine_grant", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateTable(
            name: "injection_policy",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Mode = table.Column<int>(type: "int", nullable: false),
                Revision = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_injection_policy", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.InsertData(
            table: "injection_policy",
            columns: new[] { "Id", "Mode", "Revision" },
            values: new object[] { 1, 0, new Guid("00000000-0000-0000-0000-000000000000") });

        migrationBuilder.CreateIndex(
            name: "IX_injection_machine_grant_DeviceHash",
            table: "injection_machine_grant",
            column: "DeviceHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "injection_machine_grant");

        migrationBuilder.DropTable(
            name: "injection_policy");
    }
}
