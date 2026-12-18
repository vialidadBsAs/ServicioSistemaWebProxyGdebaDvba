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
/// Marca de conexion con GDEBA. Estado en memoria del proceso (singleton).
/// No decide cuando se llega o no a GDEBA: eso lo informa el paso de conexion de cada pedido. Aca solo se guarda el estado y se
/// garantiza que una desconexion no se declare si alguien llego a GDEBA en el medio.
/// La sonda de reconexion es unica (single-flight con Interlocked) y respeta el freno configurado.
/// </summary>
public sealed class SensorConexionGdeba : ISensorConexionGdeba
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SensorConexionGdeba> _logger;
    private readonly long _intervaloSondaMs;
    private readonly object _cambioDeEstado = new();

    private volatile bool _accesible = true;
    private volatile int _origenFalla = (int)OrigenGdebaNoAccesible.ConexionIop;
    private long _exitosRegistrados;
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

    public OrigenGdebaNoAccesible? OrigenFalla => _accesible ? null : (OrigenGdebaNoAccesible)_origenFalla;

    public long ExitosRegistrados => Interlocked.Read(ref _exitosRegistrados);

    public void RegistrarExito()
    {
        lock (_cambioDeEstado)
        {
            _exitosRegistrados++;
            _accesible = true;
        }
    }

    public bool DeclararDesconexion(OrigenGdebaNoAccesible origen, long exitosAlEmpezar)
    {
        // Bajo el mismo candado que el exito: un pedido que llega justo ahora no puede quedar tapado por esta declaracion.
        lock (_cambioDeEstado)
        {
            if (_exitosRegistrados != exitosAlEmpezar)
            {
                return false;
            }

            _origenFalla = (int)origen;
            _accesible = false;
            return true;
        }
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

    // Un intento real contra GDEBA con la marca encendida. El resultado lo informa a la marca el paso de conexion por el que sale el
    // pedido: cualquier respuesta, aun de error, prueba que se llega y la apaga; si no se llega, queda encendida.
    private async Task EjecutarSondaAsync(string numeroGdebaCompleto)
    {
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            IGdebaExpedienteGateway gateway = scope.ServiceProvider.GetRequiredService<IGdebaExpedienteGateway>();
            await gateway.ConsultarExpedienteDetalladoAsync(NumeroGdebaCompleto.Create(numeroGdebaCompleto), ContextoInvocacionGdeba.Crear(OrigenInvocacionGdeba.Interactiva), CancellationToken.None);
        }
        catch (Exception ex) when (ex is GdebaOperationException || GdebaNoAccesibleException.EsNoAccesible(ex))
        {
            // GDEBA contesto con un error (el enlace esta vivo y la marca ya quedo apagada) o sigue sin llegarse: la proxima actividad
            // volvera a intentar pasado el freno.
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
}
