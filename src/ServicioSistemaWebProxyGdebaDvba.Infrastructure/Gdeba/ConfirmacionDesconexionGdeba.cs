using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion.Contracts;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

/// <summary>
/// Intentos que hace el servidor por detras cuando un pedido de pantalla no llego a GDEBA y tardo demasiado en fallar como para
/// hacer esperar a la persona: ella ya recibio su respuesta y aca se completan los intentos que faltan para confirmar la desconexion.
/// Corre una sola confirmacion a la vez; los pedidos que fallen mientras tanto esperan ese resultado.
/// </summary>
internal sealed class ConfirmacionDesconexionGdeba
{
    /// <summary>Cliente HTTP propio: solo autentica. La confirmacion clasifica por su cuenta cada intento.</summary>
    public const string NombreCliente = "GdebaConfirmacionDesconexion";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISensorConexionGdeba _sensorConexion;
    private readonly GdebaConexionOptions _opciones;
    private readonly ILogger<ConfirmacionDesconexionGdeba> _logger;
    private int _enCurso;

    public ConfirmacionDesconexionGdeba(IHttpClientFactory httpClientFactory, ISensorConexionGdeba sensorConexion, IOptions<GdebaConexionOptions> opciones, ILogger<ConfirmacionDesconexionGdeba> logger)
    {
        _httpClientFactory = httpClientFactory;
        _sensorConexion = sensorConexion;
        _opciones = opciones.Value;
        _logger = logger;
    }

    /// <summary>No bloquea ni espera. Si ya hay una confirmacion corriendo, no lanza otra.</summary>
    public void ConfirmarPorDetras(PedidoGdebaRepetible pedido, int intentosHechos, long exitosAlEmpezar, OrigenGdebaNoAccesible motivoDelUltimoIntento)
    {
        if (Interlocked.CompareExchange(ref _enCurso, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() => this.ConfirmarAsync(pedido, intentosHechos, exitosAlEmpezar, motivoDelUltimoIntento));
    }

    private async Task ConfirmarAsync(PedidoGdebaRepetible pedido, int intentosHechos, long exitosAlEmpezar, OrigenGdebaNoAccesible motivoDelUltimoIntento)
    {
        try
        {
            int intentosTotales = Math.Max(1, _opciones.IntentosParaDeclararDesconexion);
            TimeSpan pausa = TimeSpan.FromSeconds(Math.Max(0, _opciones.SegundosPausaEntreIntentos));
            OrigenGdebaNoAccesible motivo = motivoDelUltimoIntento;
            HttpClient cliente = _httpClientFactory.CreateClient(ConfirmacionDesconexionGdeba.NombreCliente);

            for (int numeroIntento = intentosHechos + 1; numeroIntento <= intentosTotales; numeroIntento++)
            {
                await Task.Delay(pausa);
                if (!_sensorConexion.Accesible || _sensorConexion.ExitosRegistrados != exitosAlEmpezar)
                {
                    // Otro pedido ya resolvio la duda: llego a GDEBA o confirmo la desconexion.
                    return;
                }

                IntentoGdeba intento = await ConfirmacionDesconexionGdeba.IntentarAsync(cliente, pedido);
                if (intento.Llego)
                {
                    intento.Descartar();
                    _sensorConexion.RegistrarExito();
                    _logger.LogInformation("La confirmacion por detras llego a GDEBA en el intento {NumeroIntento} de {IntentosTotales}: no hay desconexion.", numeroIntento, intentosTotales);
                    return;
                }

                motivo = intento.MotivoNoLlego!.Value;
                _logger.LogWarning("La confirmacion por detras no llego a GDEBA (intento {NumeroIntento} de {IntentosTotales}): {Motivo}.", numeroIntento, intentosTotales, intento.Descripcion);
                intento.Descartar();
            }

            if (_sensorConexion.DeclararDesconexion(motivo, exitosAlEmpezar))
            {
                _logger.LogWarning("Se declara GDEBA sin conexion ({Motivo}): {IntentosTotales} intentos seguidos no llegaron y nadie llego en el medio.", motivo, intentosTotales);
            }
        }
        catch (OperationCanceledException)
        {
            // Se agoto la espera de un intento: no prueba nada sobre la conexion. No se declara nada.
            _logger.LogWarning("La confirmacion por detras agoto la espera sin respuesta: no se declara desconexion.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "La confirmacion por detras de la conexion con GDEBA fallo por un motivo inesperado.");
        }
        finally
        {
            Interlocked.Exchange(ref _enCurso, 0);
        }
    }

    private static async Task<IntentoGdeba> IntentarAsync(HttpClient cliente, PedidoGdebaRepetible pedido)
    {
        using HttpRequestMessage request = pedido.CrearRequest();
        try
        {
            return IntentoGdeba.DesdeRespuesta(await cliente.SendAsync(request, CancellationToken.None));
        }
        catch (Exception ex) when (IntentoGdeba.EsFallaDeLlegada(ex))
        {
            return IntentoGdeba.DesdeFalla(ex);
        }
    }
}
