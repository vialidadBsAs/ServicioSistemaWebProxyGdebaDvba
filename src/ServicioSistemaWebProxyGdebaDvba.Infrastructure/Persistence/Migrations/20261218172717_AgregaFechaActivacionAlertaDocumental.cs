using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregaFechaActivacionAlertaDocumental : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FechaActivacion",
                table: "Perfil_AlertasDocumentales",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            // La fecha de activacion no se guardaba: las alertas que ya existen arrancan con el corte que tenian, su dia de creacion.
            migrationBuilder.Sql("UPDATE Perfil_AlertasDocumentales SET FechaActivacion = FechaCreacion;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FechaActivacion",
                table: "Perfil_AlertasDocumentales");
        }
    }
}
