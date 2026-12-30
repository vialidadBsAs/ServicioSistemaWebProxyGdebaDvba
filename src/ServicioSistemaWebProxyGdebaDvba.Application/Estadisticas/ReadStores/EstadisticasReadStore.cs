using Microsoft.Extensions.Logging;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Persistence;
using ServicioSistemaWebProxyGdebaDvba.Application.Estadisticas.Models;
using Microsoft.EntityFrameworkCore;
using ServicioSistemaWebProxyGdebaDvba.Domain.Entities;
using ServicioSistemaWebProxyGdebaDvba.Domain.Entities.Worker;
using ServicioSistemaWebProxyGdebaDvba.Domain.Enums;
using URF.Core.Abstractions;

namespace ServicioSistemaWebProxyGdebaDvba.Application.Estadisticas.ReadStores;

public sealed class EstadisticasReadStore : IEstadisticasReadStore
{
    private readonly IRepository<EstadisticaExpedientesPorTrataReadModel>
        _estadisticasRepository;
    private readonly IRepository<Expediente> _expedienteRepository;
    private readonly IRepository<EjecucionWorker> _ejecucionWorkerRepository;
    private readonly IRepository<EjecucionWorkerExpedienteDescubierto> _expedienteDescubiertoRepository;
    private readonly ILogger<EstadisticasReadStore> _logger;

    public EstadisticasReadStore(
        IRepository<EstadisticaExpedientesPorTrataReadModel> estadisticasRepository,
        IRepository<Expediente> expedienteRepository,
        IRepository<EjecucionWorker> ejecucionWorkerRepository,
        IRepository<EjecucionWorkerExpedienteDescubierto> expedienteDescubiertoRepository,
        ILogger<EstadisticasReadStore> logger)
    {
        _estadisticasRepository = estadisticasRepository;
        _expedienteRepository = expedienteRepository;
        _ejecucionWorkerRepository = ejecucionWorkerRepository;
        _expedienteDescubiertoRepository = expedienteDescubiertoRepository;
        _logger = logger;
    }

    public async Task<UltimaDeteccionExpedientesResult?> ConsultarUltimaDeteccionAsync(CancellationToken cancellationToken)
    {
        // La ultima corrida de descubrimiento que creo expedientes, cualquiera sea su origen (programada o manual) y aunque haya quedado cancelada.
        EjecucionWorker? ultimaConNuevos = await _ejecucionWorkerRepository.Queryable()
            .Where(x => x.Proceso == ProcesoWorker.DescubrimientoExpedientes && x.Creados > 0)
            .OrderByDescending(x => x.FechaInicio)
            .FirstOrDefaultAsync(cancellationToken);
        if (ultimaConNuevos is null)
        {
            return null;
        }

        var rango = await _expedienteDescubiertoRepository.Queryable()
            .Where(x => x.TipoDeteccion == TipoDeteccionExpedienteDescubierto.Nuevo && x.EjecucionWorkerDescubrimientoTrataEstado.EjecucionWorkerId == ultimaConNuevos.Id)
            .GroupBy(x => 1)
            .Select(grupo => new { Cantidad = grupo.Count(), Desde = grupo.Min(x => x.Expediente.FechaCaratulacion), Hasta = grupo.Max(x => x.Expediente.FechaCaratulacion) })
            .FirstOrDefaultAsync(cancellationToken);

        return new UltimaDeteccionExpedientesResult(
            ultimaConNuevos.FechaInicio,
            rango?.Cantidad ?? ultimaConNuevos.Creados ?? 0,
            rango?.Desde is DateTimeOffset desde ? DateOnly.FromDateTime(desde.LocalDateTime) : null,
            rango?.Hasta is DateTimeOffset hasta ? DateOnly.FromDateTime(hasta.LocalDateTime) : null);
    }

    public async Task<IReadOnlyCollection<ExpedienteCaratuladoDto>> ConsultarExpedientesCaratuladosAsync(EstadisticaExpedientesCaratuladosFiltro filtro, int maximo, CancellationToken cancellationToken)
    {
        IQuery<Expediente> query = _expedienteRepository.Query().Where(x => x.Trata != null && x.Trata.CodigoTrata == filtro.CodigoTrata);
        if (filtro.FechaDesde is DateTimeOffset desde) query = query.Where(x => x.FechaCaratulacion >= desde);
        if (filtro.FechaHastaExclusiva is DateTimeOffset hastaExclusiva) query = query.Where(x => x.FechaCaratulacion < hastaExclusiva);

        IEnumerable<Expediente> expedientes = await query
            .OrderByDescending(x => x.FechaCaratulacion)
            .Take(maximo)
            .SelectAsync(cancellationToken);

        return expedientes
            .Select(x => new ExpedienteCaratuladoDto(x.Id, x.GdebaNumeroCompleto, x.FechaCaratulacion, x.EstadoActual, x.Motivo ?? x.DescripcionAdicional, x.SectorDestino))
            .ToArray();
    }

    public async Task<IReadOnlyCollection<EstadisticaExpedientesPorTrataDto>> ConsultarTotalesExpedientesPorTrataAsync(
        EstadisticaExpedientesPorTrataFiltro filtro,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT CodigoTrata, DescripcionTrata, Estado, TotalExpedientes
            FROM dbo.fn_EstadisticaExpedientesPorTrata({0}, {1}, {2}, {3})
            """;

        try
        {
            var filas = await _estadisticasRepository
                .Query()
                .SelectSqlAsync(
                    sql,
                    EstadisticasReadStore.CrearParametros(filtro),
                    cancellationToken);

            return EstadisticasReadStore.AgruparPorTrata(filas);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error tecnico al consultar totales de expedientes por trata.");

            throw new InvalidOperationException(
                "No se pudieron consultar los totales de expedientes por trata.",
                ex);
        }
    }

    public async Task<IReadOnlyCollection<EstadisticaExpedientesPorTrataDto>> ConsultarTotalesExpedientesModificadosPorTrataAsync(EstadisticaExpedientesModificadosFiltro filtro, CancellationToken cancellationToken)
    {
        // Misma forma que los totales por trata (trata, estado, cantidad), para que la pantalla use una sola grilla para caratulados y modificados.
        List<EstadisticaExpedientesPorTrataReadModel> filas = await EstadisticasReadStore.FiltrarModificados(_expedienteRepository.Queryable(), filtro)
            .Where(x => x.Trata != null)
            .GroupBy(x => new { x.Trata!.CodigoTrata, x.Trata.DescripcionTrata, x.EstadoActual })
            .Select(grupo => new EstadisticaExpedientesPorTrataReadModel { CodigoTrata = grupo.Key.CodigoTrata, DescripcionTrata = grupo.Key.DescripcionTrata, Estado = grupo.Key.EstadoActual, TotalExpedientes = grupo.Count() })
            .ToListAsync(cancellationToken);

        return EstadisticasReadStore.AgruparPorTrata(filas);
    }

    public async Task<IReadOnlyCollection<ExpedienteModificadoDto>> ConsultarExpedientesModificadosAsync(EstadisticaExpedientesModificadosFiltro filtro, int maximo, CancellationToken cancellationToken)
    {
        return await EstadisticasReadStore.FiltrarModificados(_expedienteRepository.Queryable(), filtro)
            .OrderByDescending(x => x.FechaModificacionGdeba)
            .Take(maximo)
            .Select(x => new ExpedienteModificadoDto(x.Id, x.GdebaNumeroCompleto, x.FechaModificacionGdeba, x.FechaCaratulacion, x.EstadoActual, x.Motivo ?? x.DescripcionAdicional, x.SectorDestino))
            .ToArrayAsync(cancellationToken);
    }

    // Modificado en el rango = la ultima modificacion informada por GDEBA cae dentro y el expediente no se caratulo dentro del rango: lo
    // caratulado desde el inicio del rango es un "nuevo" del bloque de caratulados y no se repite aca. Sin fecha de caratulacion (todavia
    // sin detallar) cuenta como modificado, porque tampoco puede figurar entre los caratulados. Sin fecha de modificacion nunca figura.
    private static IQueryable<Expediente> FiltrarModificados(IQueryable<Expediente> expedientes, EstadisticaExpedientesModificadosFiltro filtro)
    {
        IQueryable<Expediente> modificados = expedientes.Where(x => x.FechaModificacionGdeba != null);
        if (filtro.CodigoTrata is string codigoTrata) modificados = modificados.Where(x => x.Trata != null && x.Trata.CodigoTrata == codigoTrata);
        if (filtro.FechaDesde is DateTimeOffset desde) modificados = modificados.Where(x => x.FechaModificacionGdeba >= desde && (x.FechaCaratulacion == null || x.FechaCaratulacion < desde));
        if (filtro.FechaHastaExclusiva is DateTimeOffset hastaExclusiva) modificados = modificados.Where(x => x.FechaModificacionGdeba < hastaExclusiva);

        return modificados;
    }

    // Una fila por trata con su total y, dentro, el desglose por estado. La misma trata puede venir en varias filas (una por estado).
    private static IReadOnlyCollection<EstadisticaExpedientesPorTrataDto> AgruparPorTrata(IEnumerable<EstadisticaExpedientesPorTrataReadModel> filas)
    {
        return filas
            .GroupBy(x => new { x.CodigoTrata, x.DescripcionTrata })
            .OrderBy(x => x.Key.CodigoTrata)
            .Select(grupoTrata => new EstadisticaExpedientesPorTrataDto(
                grupoTrata.Key.CodigoTrata,
                grupoTrata.Key.DescripcionTrata,
                grupoTrata.Sum(x => x.TotalExpedientes),
                grupoTrata
                    .OrderBy(x => x.Estado ?? string.Empty)
                    .Select(x => new EstadisticaExpedientesPorTrataEstadoDto(x.Estado, x.TotalExpedientes))
                    .ToArray()))
            .ToArray();
    }

    private static object[] CrearParametros(EstadisticaExpedientesPorTrataFiltro filtro)
    {
        return new[]
        {
            EstadisticasReadStore.CrearParametro(filtro.CodigoTrata),
            EstadisticasReadStore.CrearParametro(filtro.FechaDesde),
            EstadisticasReadStore.CrearParametro(filtro.FechaHastaExclusiva),
            EstadisticasReadStore.CrearParametro(filtro.Estado),
        };
    }

    private static object CrearParametro(object? valor)
    {
        return valor ?? DBNull.Value;
    }
}
