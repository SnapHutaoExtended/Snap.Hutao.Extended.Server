// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Extended.Server.Migrations;

/// <summary>Stores one pseudonymous result per period, player and mode.</summary>
public partial class AddHardChallengeStatistics : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "hard_challenge_records",
            columns: table => new
            {
                ScheduleId = table.Column<uint>(type: "int unsigned", nullable: false),
                PlayerKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                Multiplayer = table.Column<bool>(type: "tinyint(1)", nullable: false),
                AvatarIds = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                Difficulty = table.Column<int>(type: "int", nullable: false),
                Seconds = table.Column<int>(type: "int", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_hard_challenge_records", x => new { x.ScheduleId, x.PlayerKey, x.Multiplayer }))
            .Annotation("MySql:CharSet", "utf8mb4");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("hard_challenge_records");
    }
}
