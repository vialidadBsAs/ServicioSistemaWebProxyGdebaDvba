namespace ServicioSistemaWebProxyGdebaDvba.Application.Transversales.Conexion;

/// <summary>
/// Configuracion de la marca de conexion con GDEBA para los pedidos de pantalla.
/// </summary>
public sealed class GdebaConexionOptions
{
    public const string SectionName = "GdebaConexion";

    /// <summary>
    /// Segundos minimos entre sondas de reconexion mientras GDEBA esta marcado como caido.
    /// </summary>
    public int SegundosReintentoSonda { get; set; } = 30;

    /// <summary>
    /// Intentos seguidos de un mismo pedido que deben no llegar a GDEBA para declarar la desconexion, contando el primero.
    /// </summary>
    public int IntentosParaDeclararDesconexion { get; set; } = 3;

    /// <summary>
    /// Segundos de pausa entre un intento y el siguiente.
    /// </summary>
    public int SegundosPausaEntreIntentos { get; set; } = 2;

    /// <summary>
    /// Demora maxima de un intento fallido para repetirlo con la persona esperando. Si tardo mas, la persona recibe ya su respuesta
    /// y los intentos que faltan los hace el servidor por detras.
    /// </summary>
    public int SegundosMaximosDeFalloRapido { get; set; } = 2;
}
