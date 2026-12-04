using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BakkahHolding.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReviewFixesRound1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "PropertyTypes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "PropertyMainTypes",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "PropertyCategories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReminderAt",
                table: "Installments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderCount",
                table: "Installments",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "PropertyTypes");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "PropertyMainTypes");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "PropertyCategories");

            migrationBuilder.DropColumn(
                name: "LastReminderAt",
                table: "Installments");

            migrationBuilder.DropColumn(
                name: "ReminderCount",
                table: "Installments");
        }
    }
}
