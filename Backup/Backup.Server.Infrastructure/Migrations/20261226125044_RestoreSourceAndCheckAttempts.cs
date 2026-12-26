using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Backup.Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RestoreSourceAndCheckAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceSnapshot",
                table: "RestoreJobs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceSnapshot",
                table: "BackupJobs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastCheckAttemptAt",
                table: "BackupArtifacts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayloadKind",
                table: "BackupArtifacts",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceSnapshot",
                table: "RestoreJobs");

            migrationBuilder.DropColumn(
                name: "SourceSnapshot",
                table: "BackupJobs");

            migrationBuilder.DropColumn(
                name: "LastCheckAttemptAt",
                table: "BackupArtifacts");

            migrationBuilder.DropColumn(
                name: "PayloadKind",
                table: "BackupArtifacts");
        }
    }
}
