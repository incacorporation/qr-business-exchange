using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qrbound.POS.Data.Migrations
{
    /// <inheritdoc />
    public partial class StaffQrbound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "QrboundEmail",
                schema: "pos",
                table: "Staff",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "QrboundLinkedAt",
                schema: "pos",
                table: "Staff",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QrboundUserId",
                schema: "pos",
                table: "Staff",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Staff_QrboundUserId",
                schema: "pos",
                table: "Staff",
                column: "QrboundUserId",
                unique: true,
                filter: "[QrboundUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Staff_QrboundUserId",
                schema: "pos",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "QrboundEmail",
                schema: "pos",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "QrboundLinkedAt",
                schema: "pos",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "QrboundUserId",
                schema: "pos",
                table: "Staff");
        }
    }
}
