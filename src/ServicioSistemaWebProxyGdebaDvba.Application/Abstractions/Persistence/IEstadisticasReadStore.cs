using ServicioSistemaWebProxyGdebaDvba.Application.Estadisticas.Models;

namespace ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Persistence;

public interface IEstadisticasReadStore
{
    Task<IReadOnlyCollection<EstadisticaExpedientesPorTrataDto>>
        ConsultarTotalesExpedientesPorTrataAsync(
        EstadisticaExpedientesPorTrataFiltro filtro,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<ExpedienteCaratuladoDto>> ConsultarExpedientesCaratuladosAsync(EstadisticaExpedientesCaratuladosFiltro filtro, int maximo, CancellationToken cancellationToken);

    Task<IReadOnlyCollection<EstadisticaExpedientesPorTrataDto>> ConsultarTotalesExpedientesModificadosPorTrataAsync(EstadisticaExpedientesModificadosFiltro filtro, CancellationToken cancellationToken);

    Task<IReadOnlyCollection<ExpedienteModificadoDto>> ConsultarExpedientesModificadosAsync(EstadisticaExpedientesModificadosFiltro filtro, int maximo, CancellationToken cancellationToken);

    Task<UltimaDeteccionExpedientesResult?> ConsultarUltimaDeteccionAsync(CancellationToken cancellationToken);
}
