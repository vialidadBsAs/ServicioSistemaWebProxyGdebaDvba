using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion;
using ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion.Contracts;
using ServicioSistemaWebProxyGdebaDvba.Domain.Enums;

namespace ServicioSistemaWebProxyGdebaDvba.Infrastructure.Gdeba;

/// <summary>
/// Paso de conexion de toda llamada a GDEBA y unico lugar que decide la marca de "sin conexion" de la pantalla.
/// Un pedido de pantalla que no llega se repite hasta completar los intentos configurados; la marca se enciende solo si todos fallan
/// y en ese lapso nadie llego a GDEBA. Un pedido que llega la apaga. Los procesos pasan de largo: un intento y sin marca, porque
/// cada uno tiene su propia regla de corte.
/// </summary>
internal sealed class GdebaConexionHandler : DelegatingHandler
{
    /// <summary>Origen del pedido, que cada gateway informa al armarlo.</summary>
    public static readonly HttpRequestOptionsKey<OrigenInvocacionGdeba> OrigenDelPedido = new("Gdeba.OrigenDelPedido");

    private readonly ISensorConexionGdeba _sensorConexion;
    private readonly ConfirmacionDesconexionGdeba _confirmacionDesconexion;
    private readonly GdebaConexionOptions _opciones;
    private readonly ILogger<GdebaConexionHandler> _logger;

    public GdebaConexionHandler(ISensorConexionGdeba sensorConexion, ConfirmacionDesconexionGdeba confirmacionDesconexion, IOptions<GdebaConexionOptions> opciones, ILogger<GdebaConexionHandler> logger)
    {
        _sensorConexion = sensorConexion;
        _confirmacionDesconexion = confirmacionDesconexion;
        _opciones = opciones.Value;
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!GdebaConexionHandler.EsPedidoDePantalla(request))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        if (!_sensorConexion.Accesible)
        {
            return await this.EnviarConMarcaEncendidaAsync(request, cancellationToken);
        }

        PedidoGdebaRepetible pedido = await PedidoGdebaRepetible.CapturarAsync(request, cancellationToken);
        int intentosTotales = Math.Max(1, _opciones.IntentosParaDeclararDesconexion);
        TimeSpan pausa = TimeSpan.FromSeconds(Math.Max(0, _opciones.SegundosPausaEntreIntentos));
        TimeSpan demoraMaximaDeFalloRapido = TimeSpan.FromSeconds(Math.Max(0, _opciones.SegundosMaximosDeFalloRapido));
        // Se toma antes del primer intento: si al final cambio, alguien llego a GDEBA mientras este pedido fallaba.
        long exitosAlEmpezar = _sensorConexion.ExitosRegistrados;

        for (int numeroIntento = 1; ; numeroIntento++)
        {
            long inicio = Stopwatch.GetTimestamp();
            IntentoGdeba intento = await this.IntentarAsync(request, pedido, numeroIntento, cancellationToken);
            if (intento.Llego)
            {
                _sensorConexion.RegistrarExito();
                return intento.Respuesta!;
            }

            TimeSpan demora = Stopwatch.GetElapsedTime(inicio);
            OrigenGdebaNoAccesible motivo = intento.MotivoNoLlego!.Value;
            _logger.LogWarning("El pedido no llego a GDEBA (intento {NumeroIntento} de {IntentosTotales}, {DemoraMs} ms): {Motivo}.", numeroIntento, intentosTotales, (long)demora.TotalMilliseconds, intento.Descripcion);

            if (numeroIntento >= intentosTotales)
            {
                if (_sensorConexion.DeclararDesconexion(motivo, exitosAlEmpezar))
                {
                    _logger.LogWarning("Se declara GDEBA sin conexion ({Motivo}): {IntentosTotales} intentos seguidos no llegaron y nadie llego en el medio.", motivo, intentosTotales);
                }
                else
                {
                    _logger.LogInformation("No se declara desconexion: otro pedido llego a GDEBA mientras este fallaba.");
                }

                return intento.EntregarSinLlegar();
            }

            if (!_sensorConexion.Accesible)
            {
                // Otro pedido ya confirmo la desconexion: no tiene sentido seguir haciendo esperar a la persona.
                return intento.EntregarSinLlegar();
            }

            if (demora > demoraMaximaDeFalloRapido)
            {
                // Fallo lento: la persona recibe ya su respuesta y los intentos que faltan los hace el servidor por detras.
                _confirmacionDesconexion.ConfirmarPorDetras(pedido, numeroIntento, exitosAlEmpezar, motivo);
                return intento.EntregarSinLlegar();
            }

            intento.Descartar();
            await Task.Delay(pausa, cancellationToken);
        }
    }

    // Con la marca encendida no hay nada que confirmar: un solo intento. Si llega, la apaga; si no, queda encendida con el motivo actual.
    private async Task<HttpResponseMessage> EnviarConMarcaEncendidaAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        IntentoGdeba intento = await this.IntentarAsync(request, cancellationToken);
        if (intento.Llego)
        {
            _sensorConexion.RegistrarExito();
            _logger.LogInformation("Un pedido llego a GDEBA: se restablece la conexion.");
            return intento.Respuesta!;
        }

        _sensorConexion.DeclararDesconexion(intento.MotivoNoLlego!.Value, _sensorConexion.ExitosRegistrados);
        return intento.EntregarSinLlegar();
    }

    private async Task<IntentoGdeba> IntentarAsync(HttpRequestMessage original, PedidoGdebaRepetible pedido, int numeroIntento, CancellationToken cancellationToken)
    {
        if (numeroIntento == 1)
        {
            return await this.IntentarAsync(original, cancellationToken);
        }

        using HttpRequestMessage repeticion = pedido.CrearRequest();
        return await this.IntentarAsync(repeticion, cancellationToken);
    }

    private async Task<IntentoGdeba> IntentarAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return IntentoGdeba.DesdeRespuesta(await base.SendAsync(request, cancellationToken));
        }
        catch (Exception ex) when (IntentoGdeba.EsFallaDeLlegada(ex))
        {
            return IntentoGdeba.DesdeFalla(ex);
        }
    }

    // La marca y la respuesta desde la copia local son solo para una persona que espera en pantalla.
    private static bool EsPedidoDePantalla(HttpRequestMessage request)
    {
        return request.Options.TryGetValue(GdebaConexionHandler.OrigenDelPedido, out OrigenInvocacionGdeba origen)
            && origen is OrigenInvocacionGdeba.Interactiva or OrigenInvocacionGdeba.RefrescoManual;
    }
}
