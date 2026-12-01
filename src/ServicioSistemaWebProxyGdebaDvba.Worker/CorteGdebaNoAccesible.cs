using ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

namespace ServicioSistemaWebProxyGdebaDvba.Worker;

/// <summary>
/// Cierre de una corrida que se corto porque una llamada no llego a GDEBA. El resumen dice el motivo de esa llamada; no afirma que el
/// servidor no tenga acceso, porque la falla puede ser puntual (un pedido de token sin respuesta) mientras el resto funciona.
/// No hay reintentos fuera de agenda: la proxima corrida programada vuelve a intentar en su horario.
/// </summary>
public static class CorteGdebaNoAccesible
{
    /// <summary>Registra la advertencia (sin stack trace) y devuelve el resumen de la ejecucion.</summary>
    public static string Registrar(ILogger logger, Exception causa, string corrida)
    {
        string motivo = GdebaNoAccesibleException.DescribirMotivo(causa);
        logger.LogWarning("No se pudo llegar a GDEBA ({Motivo}). Se interrumpe {Corrida}.", motivo, corrida);
        return $"No se pudo llegar a GDEBA: {motivo}. Se interrumpió esta corrida; la próxima corrida programada vuelve a intentar.";
    }
}
