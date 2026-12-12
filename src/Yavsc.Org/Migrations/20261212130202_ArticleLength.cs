using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Yavsc.Migrations;

/// <inheritdoc />
public partial class _20261212130202_ArticleLength : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Article",
            table: "BlogSpot",
            type: "character varying(224896)",
            maxLength: 224896,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(56224)",
            oldMaxLength: 56224,
            oldNullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Article",
            table: "BlogSpot",
            type: "character varying(56224)",
            maxLength: 56224,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(224896)",
            oldMaxLength: 224896,
            oldNullable: true);
    }
}
