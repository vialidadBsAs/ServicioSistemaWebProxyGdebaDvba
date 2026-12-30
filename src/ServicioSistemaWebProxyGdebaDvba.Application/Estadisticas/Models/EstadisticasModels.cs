namespace ServicioSistemaWebProxyGdebaDvba.Application.Estadisticas.Models;

public sealed record EstadisticaExpedientesPorTrataRequest(
    string? CodigoTrata = null,
    DateOnly? FechaDesde = null,
    DateOnly? FechaHasta = null,
    string? Estado = null);

public sealed record EstadisticaExpedientesPorTrataFiltro(
    string? CodigoTrata,
    DateTimeOffset? FechaDesde,
    DateTimeOffset? FechaHastaExclusiva,
    string? Estado);

public sealed record EstadisticaExpedientesPorTrataFiltrosAplicadosDto(
    string? CodigoTrata,
    DateOnly? FechaDesde,
    DateOnly? FechaHasta,
    string? Estado);

public sealed record EstadisticaExpedientesPorTrataResult(
    DateTimeOffset ResolvedAt,
    EstadisticaExpedientesPorTrataFiltrosAplicadosDto FiltrosAplicados,
    int TotalExpedientes,
    IReadOnlyCollection<EstadisticaExpedientesPorTrataDto> Tratas);

public sealed record EstadisticaExpedientesPorTrataDto(
    string CodigoTrata,
    string? DescripcionTrata,
    int TotalExpedientes,
    IReadOnlyCollection<EstadisticaExpedientesPorTrataEstadoDto> Estados);

public sealed record EstadisticaExpedientesPorTrataEstadoDto(
    string? Estado,
    int TotalExpedientes);

// Detalle de una trata dentro de un rango de caratulacion: los expedientes concretos, del mas nuevo al mas viejo.
public sealed record EstadisticaExpedientesCaratuladosRequest(string CodigoTrata, DateOnly? FechaDesde = null, DateOnly? FechaHasta = null);

public sealed record EstadisticaExpedientesCaratuladosFiltro(string CodigoTrata, DateTimeOffset? FechaDesde, DateTimeOffset? FechaHastaExclusiva);

public sealed record EstadisticaExpedientesCaratuladosResult(
    DateTimeOffset ResolvedAt,
    string CodigoTrata,
    bool Limitado,
    IReadOnlyCollection<ExpedienteCaratuladoDto> Expedientes);

public sealed record ExpedienteCaratuladoDto(
    Guid Id,
    string NumeroGdebaCompleto,
    DateTimeOffset? FechaCaratulacion,
    string? EstadoActual,
    string? Caratula,
    string? SectorDestino);

// Ultima corrida de descubrimiento que incorporo expedientes: cuando fue, cuantos entraron y entre que fechas de caratulacion estan.
// Es el rango por defecto del bloque "Expedientes nuevos": la corrida es nocturna, asi que lo del dia nunca esta y lo util es lo ultimo incorporado.
public sealed record UltimaDeteccionExpedientesResult(DateTimeOffset FechaDeteccion, int ExpedientesNuevos, DateOnly? CaratulacionDesde, DateOnly? CaratulacionHasta);

// Expedientes modificados en un rango: caratulados antes del rango cuya ultima modificacion informada por GDEBA (Expediente.FechaModificacionGdeba)
// cae dentro. Los caratulados dentro del rango no cuentan aca: son los "nuevos" del bloque de caratulados, y asi cada expediente figura una sola vez.
// Limites del dato (medidos el 30/12/2026): solo se conserva la ultima modificacion, asi que un expediente modificado varias veces cuenta en la ultima;
// y GDEBA no informa esa fecha para una parte de los expedientes (cerca del 7 % de los recientes), que por eso nunca figuran como modificados.
// Sin CodigoTrata se piden los totales de todas las tratas; con CodigoTrata, los expedientes concretos de esa trata.
public sealed record EstadisticaExpedientesModificadosRequest(string? CodigoTrata = null, DateOnly? FechaDesde = null, DateOnly? FechaHasta = null);

public sealed record EstadisticaExpedientesModificadosFiltro(string? CodigoTrata, DateTimeOffset? FechaDesde, DateTimeOffset? FechaHastaExclusiva);

public sealed record EstadisticaExpedientesModificadosResult(DateTimeOffset ResolvedAt, string CodigoTrata, bool Limitado, IReadOnlyCollection<ExpedienteModificadoDto> Expedientes);

public sealed record ExpedienteModificadoDto(Guid Id, string NumeroGdebaCompleto, DateTimeOffset? FechaModificacion, DateTimeOffset? FechaCaratulacion, string? EstadoActual, string? Caratula, string? SectorDestino);

public sealed class EstadisticaExpedientesPorTrataReadModel
{
    public string CodigoTrata { get; set; } = string.Empty;

    public string? DescripcionTrata { get; set; }

    public string? Estado { get; set; }

    public int TotalExpedientes { get; set; }
}
