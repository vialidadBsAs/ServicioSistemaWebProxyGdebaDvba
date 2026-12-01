using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.ControlCuotas.Models;
using ServicioSistemaWebProxyGdebaDvba.Domain.Enums;
using ServicioSistemaWebProxyGdebaDvba.Domain.ValueObjects;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Transversales.Conexion;

/// <summary>
/// Circuit breaker de conexion con GDEBA. Estado en memoria del proceso (singleton).
/// La sonda de reconexion es unica (single-flight con Interlocked) y respeta el freno configurado.
/// </summary>
public sealed class SensorConexionGdeba : ISensorConexionGdeba
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SensorConexionGdeba> _logger;
    private readonly long _intervaloSondaMs;

    private volatile bool _accesible = true;
    private volatile int _origenFalla = (int)OrigenGdebaNoAccesible.ServicioGdeba;
    private int _sondaEnCurso;
    // Marca de "todavia no corrio ninguna sonda": el freno solo se aplica a partir de la primera.
    private const long SinSondaPrevia = long.MinValue;
    private long _ultimaSondaTicks = SinSondaPrevia;

    public SensorConexionGdeba(IServiceScopeFactory scopeFactory, IOptions<GdebaConexionOptions> options, ILogger<SensorConexionGdeba> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _intervaloSondaMs = Math.Max(1, options.Value.SegundosReintentoSonda) * 1000L;
    }

    public bool Accesible => _accesible;

    public void RegistrarExito() => _accesible = true;

    public OrigenGdebaNoAccesible? OrigenFalla => _accesible ? null : (OrigenGdebaNoAccesible)_origenFalla;

    public void RegistrarFalloConexion(OrigenGdebaNoAccesible origen)
    {
        _origenFalla = (int)origen;
        _accesible = false;
    }

    public void SondearSiCorresponde(string numeroGdebaCompleto)
    {
        if (_accesible || string.IsNullOrWhiteSpace(numeroGdebaCompleto))
        {
            return;
        }

        // Single-flight: solo una sonda a la vez, sin importar cuantos usuarios haya.
        if (Interlocked.CompareExchange(ref _sondaEnCurso, 1, 0) != 0)
        {
            return;
        }

        // Freno: no reintentar antes del intervalo configurado. Sin sonda previa no hay nada que frenar: restar contra el valor inicial
        // desbordaba, daba siempre negativo y la sonda no llegaba a correr nunca (el sensor quedaba caido hasta reiniciar el proceso).
        long ahora = Environment.TickCount64;
        long ultimaSonda = Interlocked.Read(ref _ultimaSondaTicks);
        if (ultimaSonda != SinSondaPrevia && ahora - ultimaSonda < _intervaloSondaMs)
        {
            Interlocked.Exchange(ref _sondaEnCurso, 0);
            return;
        }

        Interlocked.Exchange(ref _ultimaSondaTicks, ahora);
        _ = Task.Run(() => this.EjecutarSondaAsync(numeroGdebaCompleto));
    }

    private async Task EjecutarSondaAsync(string numeroGdebaCompleto)
    {
        try
        {
            await this.IntentarAccesoAsync(numeroGdebaCompleto, OrigenInvocacionGdeba.Interactiva, CancellationToken.None);
        }
        catch (Exception ex) when (GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            // Sigue caido o el gateway sigue rechazando el acceso (ya quedo registrado): la proxima actividad volvera a intentar pasado el freno.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "La sonda de reconexion con GDEBA fallo por un motivo inesperado.");
        }
        finally
        {
            Interlocked.Exchange(ref _sondaEnCurso, 0);
        }
    }

    // Un intento real contra GDEBA. Cualquier respuesta, aun de error, prueba que se llega: restablece el sensor. Si no se llega, el sensor
    // queda caido con su origen y la falla se relanza para que quien llama conozca el motivo.
    private async Task IntentarAccesoAsync(string numeroGdebaCompleto, OrigenInvocacionGdeba origen, CancellationToken cancellationToken)
    {
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            IGdebaExpedienteGateway gateway = scope.ServiceProvider.GetRequiredService<IGdebaExpedienteGateway>();
            await gateway.ConsultarExpedienteDetalladoAsync(NumeroGdebaCompleto.Create(numeroGdebaCompleto), ContextoInvocacionGdeba.Crear(origen), cancellationToken);
            this.RegistrarExito();
        }
        catch (GdebaOperationException ex) when (!GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            // GDEBA respondio aunque haya rechazado el pedido: el enlace esta vivo.
            this.RegistrarExito();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            this.RegistrarFalloConexion(GdebaNoAccesibleException.DeterminarOrigen(ex));
            throw;
        }
    }
}
