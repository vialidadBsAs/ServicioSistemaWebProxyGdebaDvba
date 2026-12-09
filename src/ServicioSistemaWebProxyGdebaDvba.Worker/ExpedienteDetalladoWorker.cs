using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Seguridad.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Seguridad.Models;
using ServicioSistemaWebProxyGdebaDvba.Application.Workers.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Application.Workers.Models;
using ServicioSistemaWebProxyGdebaDvba.Domain.Enums;

namespace ServicioSistemaWebProxyGdebaDvba.Worker;

public sealed class ExpedienteDetalladoWorker : BackgroundService
{
    // La corrida es una sola por dia: si no llega a GDEBA espera y sigue ella misma, en lugar de depender de una corrida posterior.
    private const int ReintentosPorGdebaNoAccesible = 3;
    private static readonly TimeSpan EsperaAntesDeReintentar = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExpedienteDetalladoWorker> _logger;

    public ExpedienteDetalladoWorker(IServiceScopeFactory scopeFactory, ILogger<ExpedienteDetalladoWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await this.CerrarEjecucionesInterrumpidasAsync(stoppingToken);
        // Una sola corrida programada por dia, como el descubrimiento: lee lo pendiente (seguidos, movidos y nuevos) y no se repite. Lo que
        // exceda el lote maximo queda pendiente para la noche siguiente.
        DateOnly? fechaEjecutada = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            // Ninguna excepcion del ciclo debe tumbar el host (StopHost detendria los tres workers): se loguea y se continua en la proxima vuelta.
            try
            {
                ConfiguracionProgramadaWorkerDto configuracion = await this.ObtenerConfiguracionAsync(stoppingToken);
                bool ejecutoSolicitudManual = await this.EjecutarSolicitudManualAsync(configuracion, stoppingToken);
                DateOnly fecha = DateOnly.FromDateTime(DateTime.Now);
                if (!ejecutoSolicitudManual && configuracion.Habilitado && fechaEjecutada != fecha && this.EstaDentroDeLaVentana(configuracion))
                {
                    if (!await this.YaSeEjecutoCorridaProgramadaAsync(fecha, stoppingToken))
                    {
                        await this.EjecutarCorridaProgramadaAsync(configuracion, stoppingToken);
                    }

                    fechaEjecutada = fecha;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error inesperado en el ciclo del worker de expediente detallado; el worker continua.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    private async Task<bool> EjecutarSolicitudManualAsync(ConfiguracionProgramadaWorkerDto configuracion, CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        EjecucionWorkerIniciada? ejecucion = await ejecucionesWorker.TomarSolicitudManualAsync(ProcesoWorker.ExpedienteDetallado, cancellationToken);
        if (ejecucion is null) return false;

        try
        {
            DetallarExpedientesPendientesResult resultado = await this.DetallarEnSubLotesAsync(ejecucion.EjecucionId, Math.Max(1, configuracion.TamanoLote ?? 1), OrigenInvocacionGdeba.Administrativo, cancellationToken);
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, this.ResolverEstadoEjecucion(resultado), this.CrearResumenResultado(resultado, Math.Max(1, configuracion.TamanoLote ?? 1), esManual: true), resultado.Procesados, resultado.Detallados, resultado.Errores);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (GdebaNoAccesibleException.EsNoAccesible(exception))
        {
            string resumen = CorteGdebaNoAccesible.Registrar(_logger, exception, "el detalle de expedientes");
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, EstadoEjecucionWorker.Fallida, resumen, null, null, 1);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "La solicitud manual de expediente detallado finalizo con error.");
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, EstadoEjecucionWorker.Fallida, "La ejecucion manual finalizo con error. Consulte el registro tecnico.", null, null, 1);
        }

        return true;
    }

    private async Task EjecutarCorridaProgramadaAsync(ConfiguracionProgramadaWorkerDto configuracion, CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        EjecucionWorkerIniciada ejecucion = await ejecucionesWorker.IniciarEjecucionProgramadaAsync(ProcesoWorker.ExpedienteDetallado, cancellationToken);
        try
        {
            DetallarExpedientesPendientesResult resultado = await this.DetallarEnSubLotesAsync(ejecucion.EjecucionId, Math.Max(1, configuracion.TamanoLote ?? 1), OrigenInvocacionGdeba.WorkerProgramado, cancellationToken);
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, this.ResolverEstadoEjecucion(resultado), this.CrearResumenResultado(resultado, Math.Max(1, configuracion.TamanoLote ?? 1), esManual: false), resultado.Procesados, resultado.Detallados, resultado.Errores);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (GdebaNoAccesibleException.EsNoAccesible(exception))
        {
            string resumen = CorteGdebaNoAccesible.Registrar(_logger, exception, "el detalle de expedientes");
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, EstadoEjecucionWorker.Fallida, resumen, null, null, 1);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "La corrida programada de expediente detallado finalizo con error.");
            await this.FinalizarEnScopeLimpioAsync(ejecucion.EjecucionId, EstadoEjecucionWorker.Fallida, "La corrida programada finalizo con error. Consulte el registro tecnico.", null, null, 1);
        }
    }

    private async Task<DetallarExpedientesPendientesResult> DetallarEnSubLotesAsync(Guid ejecucionId, int tamanoLote, OrigenInvocacionGdeba origen, CancellationToken cancellationToken)
    {
        // El lote se procesa en sub-lotes con scope y DbContext propios: la memoria no crece con el tamano del lote, el costo de cada guardado se mantiene constante y un contexto danado por un item no contamina el resto de la corrida.
        const int TamanoSubLote = 50;
        await this.SellarLoteEnScopeLimpioAsync(ejecucionId, tamanoLote);
        int procesados = 0;
        int detallados = 0;
        int errores = 0;
        int pendientesRestantes = 0;
        int refrescados = 0;
        int refrescosPendientes = 0;
        bool cancelada = false;
        CorteAccesoGdeba? corte = null;
        int reintentosDeAcceso = 0;
        bool esperarAntesDeSeguir = false;
        // El lote es el maximo de la ejecucion completa; en cada sub-lote van primero los seguidos y lo modificado. Si alguna vez lo pendiente
        // supera el lote, el resto queda para la corrida del dia siguiente: el resumen informa cuantos quedan.
        while (procesados < tamanoLote)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (esperarAntesDeSeguir)
            {
                esperarAntesDeSeguir = false;
                if (await this.EsperarAntesDeReintentarAsync(ejecucionId, cancellationToken))
                {
                    cancelada = true;
                    break;
                }
            }

            int cantidad = Math.Min(TamanoSubLote, tamanoLote - procesados);
            using IServiceScope scope = _scopeFactory.CreateScope();
            this.ConfigurarAplicacionActual(scope.ServiceProvider);
            IExpedienteDetalladoWorkerService expedienteDetalladoWorkerService = scope.ServiceProvider.GetRequiredService<IExpedienteDetalladoWorkerService>();
            IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
            // La cancelacion se chequea por expediente (respuesta en segundos); el avance se persiste por sub-lote (aproximacion barata).
            Func<CancellationToken, Task<bool>> cancelacionSolicitada = ct => ejecucionesWorker.EstaCancelacionSolicitadaAsync(ejecucionId, ct);
            DetallarExpedientesPendientesResult resultado = await expedienteDetalladoWorkerService.DetallarPendientesAsync(cantidad, origen, cancelacionSolicitada, cancellationToken);
            procesados += resultado.Procesados;
            detallados += resultado.Detallados;
            errores += resultado.Errores;
            refrescados += resultado.Refrescados;
            pendientesRestantes = resultado.PendientesRestantes;
            refrescosPendientes = resultado.RefrescosPendientes;
            await ejecucionesWorker.RegistrarAvanceEjecucionAsync(ejecucionId, procesados, CancellationToken.None);
            if (resultado.Corte is CorteAccesoGdeba corteDelSubLote)
            {
                // No se llego a GDEBA. Como la corrida ya no se repite en la noche, es ella misma la que espera y sigue desde el expediente
                // que quedo sin leer; recien cuando se agotan los reintentos se corta y lo pendiente queda para la corrida siguiente.
                if (reintentosDeAcceso >= ExpedienteDetalladoWorker.ReintentosPorGdebaNoAccesible)
                {
                    corte = corteDelSubLote;
                    break;
                }

                reintentosDeAcceso++;
                esperarAntesDeSeguir = true;
                _logger.LogWarning("No se pudo llegar a GDEBA al leer el expediente {NumeroExpediente}: {Motivo}. Se espera {MinutosEspera} minutos y se reintenta ({Reintento} de {ReintentosMaximos}).",
                    corteDelSubLote.NumeroExpediente, corteDelSubLote.Motivo, ExpedienteDetalladoWorker.EsperaAntesDeReintentar.TotalMinutes, reintentosDeAcceso, ExpedienteDetalladoWorker.ReintentosPorGdebaNoAccesible);
                continue;
            }

            if (resultado.Cancelada)
            {
                cancelada = true;
                break;
            }

            if (resultado.Procesados < cantidad)
            {
                break;
            }
        }

        return new DetallarExpedientesPendientesResult(procesados, detallados, errores, pendientesRestantes, refrescados, refrescosPendientes, cancelada, corte, reintentosDeAcceso);
    }

    // Espera antes de volver a intentar el acceso a GDEBA. La cancelacion pedida desde la pantalla se atiende tambien durante la espera.
    private async Task<bool> EsperarAntesDeReintentarAsync(Guid ejecucionId, CancellationToken cancellationToken)
    {
        TimeSpan pasoDeEspera = TimeSpan.FromSeconds(15);
        DateTimeOffset finDeLaEspera = DateTimeOffset.Now.Add(ExpedienteDetalladoWorker.EsperaAntesDeReintentar);
        while (DateTimeOffset.Now < finDeLaEspera)
        {
            await Task.Delay(pasoDeEspera, cancellationToken);
            using IServiceScope scope = _scopeFactory.CreateScope();
            IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
            if (await ejecucionesWorker.EstaCancelacionSolicitadaAsync(ejecucionId, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private async Task SellarLoteEnScopeLimpioAsync(Guid ejecucionId, int tamanoLote)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        await ejecucionesWorker.SellarLoteEjecucionAsync(ejecucionId, tamanoLote, CancellationToken.None);
    }

    private async Task FinalizarEnScopeLimpioAsync(Guid ejecucionId, EstadoEjecucionWorker estado, string resumen, int? procesados, int? detallados, int errores)
    {
        // La corrida comparte un DbContext que puede quedar con entidades invalidas tras un fallo de persistencia; el cierre de la ejecucion se confirma siempre en un contexto limpio.
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        await ejecucionesWorker.FinalizarEjecucionAsync(ejecucionId, estado, resumen, procesados, detallados, null, errores, CancellationToken.None);
    }

    private async Task<ConfiguracionProgramadaWorkerDto> ObtenerConfiguracionAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IConfiguracionProgramadaWorkerService configuracionesWorker = scope.ServiceProvider.GetRequiredService<IConfiguracionProgramadaWorkerService>();
        return await configuracionesWorker.ObtenerAsync(ProcesoWorker.ExpedienteDetallado, cancellationToken);
    }

    private async Task CerrarEjecucionesInterrumpidasAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        int cerradas = await ejecucionesWorker.CerrarEjecucionesInterrumpidasAsync(ProcesoWorker.ExpedienteDetallado, cancellationToken);
        if (cerradas > 0)
        {
            _logger.LogWarning("Al iniciar el Worker se marcaron como fallidas {Cerradas} ejecuciones de expediente detallado interrumpidas por un reinicio.", cerradas);
        }
    }

    private async Task<bool> YaSeEjecutoCorridaProgramadaAsync(DateOnly fecha, CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        IWorkerExecutionService ejecucionesWorker = scope.ServiceProvider.GetRequiredService<IWorkerExecutionService>();
        DateTimeOffset? ultimaEjecucionProgramada = await ejecucionesWorker.ObtenerUltimaEjecucionProgramadaAsync(ProcesoWorker.ExpedienteDetallado, cancellationToken);
        return ultimaEjecucionProgramada is DateTimeOffset ultima && DateOnly.FromDateTime(ultima.LocalDateTime) == fecha;
    }

    private void ConfigurarAplicacionActual(IServiceProvider serviceProvider)
    {
        ICurrentApplicationAccessor currentApplicationAccessor = serviceProvider.GetRequiredService<ICurrentApplicationAccessor>();
        currentApplicationAccessor.Current = new CurrentApplication("worker", "Worker de expediente detallado");
    }

    private string CrearResumenResultado(DetallarExpedientesPendientesResult resultado, int tamanoLote, bool esManual)
    {
        if (resultado.Corte is CorteAccesoGdeba corte)
        {
            return $"No se pudo llegar a GDEBA al leer {corte.NumeroExpediente}: {corte.Motivo}. Se reintentó {resultado.ReintentosDeAcceso} veces, con {ExpedienteDetalladoWorker.EsperaAntesDeReintentar.TotalMinutes} minutos de espera cada vez, sin éxito. Antes del corte se leyeron {resultado.Procesados} expedientes (detallados: {resultado.Detallados}; con error: {resultado.Errores}). Lo pendiente queda para la próxima corrida.";
        }

        if (resultado.Cancelada)
        {
            return $"La ejecución fue cancelada a pedido. Expedientes procesados: {resultado.Procesados} de {tamanoLote}. Detallados: {resultado.Detallados} (refrescados por modificación en GDEBA: {resultado.Refrescados}). Errores: {resultado.Errores}. Quedan {resultado.PendientesRestantes} expedientes sin detallar y {resultado.RefrescosPendientes} por refrescar.";
        }

        if (resultado.Procesados == 0)
        {
            return esManual
                ? "La ejecución manual fue omitida: no hay expedientes pendientes de detalle ni de refresco."
                : "La corrida programada fue omitida: no hay expedientes pendientes de detalle ni de refresco.";
        }

        string tipoEjecucion = esManual ? "Ejecución manual completada." : "Corrida programada completada.";
        return $"{tipoEjecucion} Expedientes procesados: {resultado.Procesados}. Detallados: {resultado.Detallados} (refrescados por modificación en GDEBA: {resultado.Refrescados}). Errores: {resultado.Errores}. Quedan {resultado.PendientesRestantes} expedientes sin detallar y {resultado.RefrescosPendientes} por refrescar.{this.DescribirReintentos(resultado)}";
    }

    // Deja dicho en el resumen que la corrida tuvo que esperar a GDEBA, aunque haya terminado bien.
    private string DescribirReintentos(DetallarExpedientesPendientesResult resultado)
    {
        if (resultado.ReintentosDeAcceso == 0) return string.Empty;

        string veces = resultado.ReintentosDeAcceso == 1 ? "1 vez" : $"{resultado.ReintentosDeAcceso} veces";
        return $" Durante la corrida no se pudo llegar a GDEBA {veces}: se esperó {ExpedienteDetalladoWorker.EsperaAntesDeReintentar.TotalMinutes} minutos y se continuó.";
    }

    private EstadoEjecucionWorker ResolverEstadoEjecucion(DetallarExpedientesPendientesResult resultado)
    {
        if (resultado.Corte is not null) return EstadoEjecucionWorker.Fallida;

        if (resultado.Cancelada) return EstadoEjecucionWorker.Cancelada;

        return resultado.Procesados == 0 ? EstadoEjecucionWorker.Omitida : EstadoEjecucionWorker.Finalizada;
    }

    private bool EstaDentroDeLaVentana(ConfiguracionProgramadaWorkerDto configuracion)
    {
        TimeOnly horaActual = TimeOnly.FromDateTime(DateTime.Now);
        if (configuracion.HoraInicioLocal == configuracion.HoraFinLocal) return true;

        return configuracion.HoraInicioLocal < configuracion.HoraFinLocal
            ? horaActual >= configuracion.HoraInicioLocal && horaActual < configuracion.HoraFinLocal
            : horaActual >= configuracion.HoraInicioLocal || horaActual < configuracion.HoraFinLocal;
    }
}
