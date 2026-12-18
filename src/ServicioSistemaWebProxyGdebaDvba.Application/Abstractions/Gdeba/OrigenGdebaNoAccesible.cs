namespace ServicioSistemaWebProxyGdebaDvba.Application.Abstractions.Gdeba;

/// <summary>
/// En que paso se corto el acceso a GDEBA. El camino de un pedido es: este servidor, IOP (entrega el token y deja pasar) y GDEBA.
/// Para el usuario el efecto es el mismo (se trabaja con la copia local), pero el aviso de "sin conexion" lo informa para saber
/// a quien reclamar.
/// </summary>
public enum OrigenGdebaNoAccesible
{
    /// <summary>GDEBA no responde: IOP dejo pasar el pedido y contesto que el servicio no esta disponible (HTTP 503).</summary>
    ServicioGdeba = 1,

    /// <summary>IOP no autoriza el acceso: no entrego el token o rechazo el pedido (HTTP 401/403).</summary>
    CredencialesIop = 2,

    /// <summary>Sin conexion con IOP: no hubo ninguna respuesta, ni del servicio de tokens ni del pedido.</summary>
    ConexionIop = 3
}
