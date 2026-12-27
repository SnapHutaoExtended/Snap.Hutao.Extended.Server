// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Snap.Hutao.Extended.Server.Migrations;

/// <summary>Preserve the contents of withdrawn client announcements.</summary>
public partial class WithdrawAnnouncement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "WithdrawnAt",
            table: "announcements",
            type: "bigint",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "WithdrawnAt", table: "announcements");
    }
}
