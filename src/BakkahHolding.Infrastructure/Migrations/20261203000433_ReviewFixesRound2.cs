using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BakkahHolding.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReviewFixesRound2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "States",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionBn",
                table: "Promotions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermsAndConditionsBn",
                table: "Promotions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleBn",
                table: "Promotions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BodyBn",
                table: "EmailTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubjectBn",
                table: "EmailTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "Countries",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "Cities",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionBn",
                table: "Campaigns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "Campaigns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "BlogTags",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                table: "BlogCategories",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "States");

            migrationBuilder.DropColumn(
                name: "DescriptionBn",
                table: "Promotions");

            migrationBuilder.DropColumn(
                name: "TermsAndConditionsBn",
                table: "Promotions");

            migrationBuilder.DropColumn(
                name: "TitleBn",
                table: "Promotions");

            migrationBuilder.DropColumn(
                name: "BodyBn",
                table: "EmailTemplates");

            migrationBuilder.DropColumn(
                name: "SubjectBn",
                table: "EmailTemplates");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "Countries");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "Cities");

            migrationBuilder.DropColumn(
                name: "DescriptionBn",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "Campaigns");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "BlogTags");

            migrationBuilder.DropColumn(
                name: "NameBn",
                table: "BlogCategories");
        }
    }
}
