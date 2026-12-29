using ServicioSistemaWebProxyGdebaDvba.Application.Documentos.Models;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.ControlCuotas.Models;

namespace ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

public interface IGdebaDocumentoGateway
{
    Task<GdebaDocumentoDetalleDto?> BuscarDetallePorNumeroAsync(string numeroDocumento, ContextoInvocacionGdeba contextoInvocacion, CancellationToken cancellationToken);
    Task<GdebaDocumentoPdfDto?> BuscarPdfPorNumeroAsync(string numeroDocumento, ContextoInvocacionGdeba contextoInvocacion, CancellationToken cancellationToken);

    /// <summary>
    /// Pregunta a GDEBA si acepta un usuario de consulta, sin pedir ningun documento. False solo cuando GDEBA lo rechaza;
    /// si GDEBA no llega a contestar la pregunta, falla con la excepcion del pedido y no se sabe nada del usuario.
    /// </summary>
    Task<bool> UsuarioDeConsultaEsAceptadoAsync(string usuarioConsulta, ContextoInvocacionGdeba contextoInvocacion, CancellationToken cancellationToken);
}
