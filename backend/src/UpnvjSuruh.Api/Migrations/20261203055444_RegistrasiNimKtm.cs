using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UpnvjSuruh.Api.Migrations
{
    /// <inheritdoc />
    public partial class RegistrasiNimKtm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlasanPenolakan",
                table: "Users",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DiverifikasiOlehAdminId",
                table: "Users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DiverifikasiPada",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FotoKtm",
                table: "Users",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Nim",
                table: "Users",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatusVerifikasi",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifikasiDiajukanPada",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Nim",
                table: "Users",
                column: "Nim",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_StatusVerifikasi_VerifikasiDiajukanPada",
                table: "Users",
                columns: new[] { "StatusVerifikasi", "VerifikasiDiajukanPada" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Nim",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_StatusVerifikasi_VerifikasiDiajukanPada",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AlasanPenolakan",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DiverifikasiOlehAdminId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DiverifikasiPada",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "FotoKtm",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Nim",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "StatusVerifikasi",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "VerifikasiDiajukanPada",
                table: "Users");
        }
    }
}
