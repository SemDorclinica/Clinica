using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinica.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SenhaNaChegada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SenhaNaChegada",
                table: "Agendamentos",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SenhaNaChegadaEm",
                table: "Agendamentos",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SenhaNaChegadaPor",
                table: "Agendamentos",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SenhaNaChegada",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "SenhaNaChegadaEm",
                table: "Agendamentos");

            migrationBuilder.DropColumn(
                name: "SenhaNaChegadaPor",
                table: "Agendamentos");
        }
    }
}
